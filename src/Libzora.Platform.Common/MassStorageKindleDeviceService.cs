using System.Security.Cryptography;
using System.Text;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Platform.Common;

/// <summary>
/// Cross-platform reader implementation for devices exposed as a mounted
/// filesystem. Windows keeps its WPD implementation for MTP-only devices.
/// </summary>
public sealed partial class MassStorageKindleDeviceService : IKindleDeviceService
{
    private const long MaximumMetadataFileSize = 128L * 1024 * 1024;
    private const int FileOperationRetryAttempts = 30;
    private const int FileOperationRetryDelayMilliseconds = 100;
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".epub", ".pdf", ".mobi", ".azw3", ".azw", ".prc", ".kfx"
    };

    private readonly KindleScanCacheStore _scanCache;
    private readonly KindleAnnotationReadCache _annotationReadCache = new();
    private readonly AppPaths _paths;
    private readonly IMetadataService _metadata;
    private readonly IBookFormatConverter _formatConverter;
    private readonly string _coverCacheDirectory;
    private readonly IReadOnlyList<string> _mountRoots;
    private readonly Func<KindleDevice, CancellationToken, Task> _eject;

    public MassStorageKindleDeviceService(
        AppPaths paths,
        IMetadataService metadata,
        IEnumerable<string>? mountRoots = null,
        Func<KindleDevice, CancellationToken, Task>? eject = null,
        IBookFormatConverter? formatConverter = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
        _scanCache = new KindleScanCacheStore(paths);
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        _formatConverter = formatConverter ?? new BookFormatConversionService();
        _coverCacheDirectory = Path.Combine(paths.Covers, "kindle");
        Directory.CreateDirectory(_coverCacheDirectory);
        _mountRoots = (mountRoots ?? DefaultMountRoots())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToArray();
        _eject = eject ?? ((_, _) => throw new PlatformNotSupportedException("This platform head has no safe-eject implementation."));
    }

    public Task<IReadOnlyList<KindleDevice>> DetectDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<KindleDevice>>(() => DetectDevices(cancellationToken), cancellationToken);

    public Task<IReadOnlyList<KindleBook>> ScanBooksAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
        ScanBooksProgressivelyAsync(device, null, cancellationToken);

    public Task<IReadOnlyList<KindleBook>> GetCachedBooksAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
        _scanCache.GetCachedBooksAsync(device.Identity, cancellationToken);

    public async Task<IReadOnlyList<KindleBook>> ScanBooksProgressivelyAsync(
        KindleDevice device,
        IProgress<KindleScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureMassStorage(device);
        if (!Directory.Exists(device.RootPath))
            throw new IOException("设备已断开，请重新连接并解锁设备后重试。");
        var documents = GetDocumentsRoot(device);
        if (!Directory.Exists(documents)) return [];

        var books = await Task.Run(() =>
        {
            var enumerated = new List<KindleBook>();
            var discovered = new List<KindleBook>();
            foreach (var path in EnumerateBookFiles(documents, device.Profile, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(path);
                    var book = new KindleBook
                    {
                        RelativePath = Path.GetRelativePath(device.RootPath, path),
                        Format = info.Extension.TrimStart('.').ToLowerInvariant(),
                        Size = info.Length,
                        ModifiedAt = info.LastWriteTimeUtc
                    };
                    SetFallbackMetadata(book);
                    enumerated.Add(book);
                    discovered.Add(CloneBook(book));
                    if (enumerated.Count == 1 || discovered.Count >= 16)
                    {
                        progress?.Report(new KindleScanProgress(KindleScanStage.Discovered, discovered.ToArray(), [], 0, 0));
                        discovered.Clear();
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            if (discovered.Count > 0)
                progress?.Report(new KindleScanProgress(KindleScanStage.Discovered, discovered.ToArray(), [], 0, 0));
            return enumerated;
        }, cancellationToken).ConfigureAwait(false);

        var cached = await _scanCache.GetDeviceEntriesAsync(device.Identity, cancellationToken).ConfigureAwait(false);
        var deviceIndex = device.Profile.SupportsRootIndex
            ? await Task.Run(() => KindleDeviceIndex.TryRead(device.RootPath), cancellationToken).ConfigureAwait(false)
            : null;
        var deviceIndexMap = KindleDeviceIndex.ToDictionary(deviceIndex, device.Profile.BooksDirectory);

        var entries = new List<KindleScanCacheEntry>(books.Count);
        var visible = new List<KindleBook>(books.Count);
        var coverPending = new List<CoverHydrationWork>();
        var pending = new List<KindleBook>();

        foreach (var book in books)
        {
            var cacheKey = book.RelativePath.Replace('/', '\\').TrimStart('\\');
            var indexKey = KindleDeviceIndex.NormalizeKey(book.RelativePath, device.Profile.BooksDirectory);
            if (cached.TryGetValue(cacheKey, out var entry)
                && entry.Matches(book.Size, book.ModifiedAt))
            {
                if (book.Size > MaximumMetadataFileSize && !entry.IsDictionary && !entry.LargeMetadataAttempted)
                {
                    // Explicit local retry (e.g. legacy large-book cache without LargeMetadataAttempted):
                    // do not short-circuit via the device-root index.
                    visible.Add(book);
                    pending.Add(book);
                    continue;
                }

                book.Format = entry.Format;
                book.Title = entry.Title;
                book.Authors = entry.Authors;
                book.Sha256 = entry.Sha256;
                book.CoverPath = entry.CoverPath is not null && File.Exists(entry.CoverPath)
                    ? entry.CoverPath
                    : null;

                if (entry.IsDictionary)
                {
                    entries.Add(entry);
                    continue;
                }

                var needsCoverHydration = entry.CoverPath is not null
                    ? book.CoverPath is null
                    : entry.HasEmbeddedCover || !string.IsNullOrWhiteSpace(entry.ThumbnailFileName);
                if (!needsCoverHydration)
                {
                    entries.Add(entry);
                    visible.Add(book);
                    continue;
                }

                var thumbName = entry.ThumbnailFileName;
                if (string.IsNullOrWhiteSpace(thumbName)
                    && deviceIndexMap.TryGetValue(indexKey, out var indexedForThumb)
                    && indexedForThumb.Matches(book.Size, book.ModifiedAt))
                {
                    thumbName = indexedForThumb.ThumbnailFileName;
                }

                visible.Add(book);
                coverPending.Add(new CoverHydrationWork(
                    book,
                    thumbName,
                    HasEmbeddedCover: entry.HasEmbeddedCover || !string.IsNullOrWhiteSpace(entry.CoverPath)));
                continue;
            }

            if (deviceIndexMap.TryGetValue(indexKey, out var indexed)
                && indexed.Matches(book.Size, book.ModifiedAt)
                && (indexed.IsDictionary || !string.IsNullOrWhiteSpace(indexed.Sha256)))
            {
                ApplyIndexedMetadataOnly(device, book, indexed);
                if (indexed.IsDictionary)
                {
                    entries.Add(new KindleScanCacheEntry
                    {
                        DeviceIdentity = device.Identity,
                        RelativePath = book.RelativePath,
                        Size = book.Size,
                        ModifiedAt = book.ModifiedAt,
                        Format = book.Format,
                        Title = book.Title,
                        Authors = book.Authors,
                        Sha256 = book.Sha256,
                        CoverPath = null,
                        ThumbnailFileName = indexed.ThumbnailFileName,
                        HasEmbeddedCover = false,
                        IsDictionary = true,
                        LargeMetadataAttempted = true
                    });
                    continue;
                }

                if (book.CoverPath is not null
                    || (string.IsNullOrWhiteSpace(indexed.ThumbnailFileName) && !indexed.HasEmbeddedCover))
                {
                    entries.Add(new KindleScanCacheEntry
                    {
                        DeviceIdentity = device.Identity,
                        RelativePath = book.RelativePath,
                        Size = book.Size,
                        ModifiedAt = book.ModifiedAt,
                        Format = book.Format,
                        Title = book.Title,
                        Authors = book.Authors,
                        Sha256 = book.Sha256,
                        CoverPath = book.CoverPath,
                        ThumbnailFileName = indexed.ThumbnailFileName,
                        HasEmbeddedCover = indexed.HasEmbeddedCover || !string.IsNullOrWhiteSpace(book.CoverPath),
                        IsDictionary = false,
                        LargeMetadataAttempted = true
                    });
                    visible.Add(book);
                    continue;
                }

                visible.Add(book);
                coverPending.Add(new CoverHydrationWork(book, indexed.ThumbnailFileName, indexed.HasEmbeddedCover));
                continue;
            }

            visible.Add(book);
            pending.Add(book);
        }

        var processed = books.Count - pending.Count - coverPending.Count;
        progress?.Report(new KindleScanProgress(
            KindleScanStage.Enumerated,
            visible.Select(CloneBook).ToArray(),
            [],
            processed,
            books.Count));

        if (coverPending.Count > 0)
        {
            foreach (var work in coverPending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await TryHydrateCoverAsync(device, work, documents, cancellationToken).ConfigureAwait(false);
                processed++;
                var hydratedCover = !string.IsNullOrWhiteSpace(work.Book.CoverPath);
                entries.Add(new KindleScanCacheEntry
                {
                    DeviceIdentity = device.Identity,
                    RelativePath = work.Book.RelativePath,
                    Size = work.Book.Size,
                    ModifiedAt = work.Book.ModifiedAt,
                    Format = work.Book.Format,
                    Title = work.Book.Title,
                    Authors = work.Book.Authors,
                    Sha256 = work.Book.Sha256,
                    CoverPath = work.Book.CoverPath,
                    ThumbnailFileName = hydratedCover ? work.ThumbnailFileName : null,
                    HasEmbeddedCover = hydratedCover,
                    IsDictionary = false,
                    LargeMetadataAttempted = true
                });
                progress?.Report(new KindleScanProgress(
                    KindleScanStage.Enriched,
                    [CloneBook(work.Book)],
                    [],
                    processed,
                    books.Count));
            }
        }

        if (pending.Count > 0)
        {
            var gate = new SemaphoreSlim(2);
            var sync = new object();
            var tasks = pending.Select(async book =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var source = ResolveWithinRoot(device.RootPath, book.RelativePath, documents);
                    var isDictionary = false;
                    string? thumbnailFileName = null;
                    var cacheable = false;
                    try
                    {
                        isDictionary = await KindleBookClassifier.IsDictionaryAsync(source, cancellationToken).ConfigureAwait(false);
                        if (!isDictionary)
                        {
                            book.Sha256 = await Hashing.Sha256Async(source, cancellationToken).ConfigureAwait(false);
                            thumbnailFileName = await EnrichBookAsync(device, book, source, cancellationToken).ConfigureAwait(false);
                        }
                        cacheable = true;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                    }

                    KindleScanProgress report;
                    lock (sync)
                    {
                        processed++;
                        if (cacheable)
                        {
                            entries.Add(new KindleScanCacheEntry
                            {
                                DeviceIdentity = device.Identity,
                                RelativePath = book.RelativePath,
                                Size = book.Size,
                                ModifiedAt = book.ModifiedAt,
                                Format = book.Format,
                                Title = book.Title,
                                Authors = book.Authors,
                                Sha256 = book.Sha256,
                                CoverPath = book.CoverPath,
                                ThumbnailFileName = thumbnailFileName,
                                HasEmbeddedCover = !isDictionary && !string.IsNullOrWhiteSpace(book.CoverPath),
                                IsDictionary = isDictionary,
                                LargeMetadataAttempted = true
                            });
                        }

                        if (isDictionary)
                        {
                            visible.RemoveAll(candidate => candidate.RelativePath.Equals(
                                book.RelativePath,
                                StringComparison.OrdinalIgnoreCase));
                            report = new KindleScanProgress(
                                KindleScanStage.Enriched, [], [book.RelativePath], processed, books.Count);
                        }
                        else
                        {
                            report = new KindleScanProgress(
                                KindleScanStage.Enriched, [CloneBook(book)], [], processed, books.Count);
                        }
                    }
                    progress?.Report(report);
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        try { await _scanCache.ReplaceDeviceEntriesAsync(device.Identity, entries, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }

        if (device.Profile.SupportsRootIndex)
        {
            var (updatedIndex, changed) = KindleDeviceIndex.BuildUpdated(
                deviceIndex,
                entries,
                device.Profile.BooksDirectory,
                books);
            if (changed)
            {
                await Task.Run(
                    () => KindleDeviceIndex.TryWriteMassStorage(device.RootPath, updatedIndex),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        return visible;
    }

    private sealed record CoverHydrationWork(
        KindleBook Book,
        string? ThumbnailFileName,
        bool HasEmbeddedCover);

    private void ApplyIndexedMetadataOnly(KindleDevice device, KindleBook book, KindleDeviceIndexEntry indexed)
    {
        if (!string.IsNullOrWhiteSpace(indexed.Format))
            book.Format = indexed.Format.Trim().ToLowerInvariant();
        book.Sha256 = indexed.Sha256 ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(indexed.Title))
            book.Title = indexed.Title.Trim();
        if (!string.IsNullOrWhiteSpace(indexed.Authors))
            book.Authors = indexed.Authors.Trim();

        var coverKey = GetCoverCacheKey(device, book);
        foreach (var ext in new[] { ".jpg", ".png" })
        {
            var candidate = Path.Combine(_coverCacheDirectory, coverKey + ext);
            if (File.Exists(candidate))
            {
                book.CoverPath = candidate;
                break;
            }
        }
    }

    private async Task TryHydrateCoverAsync(
        KindleDevice device,
        CoverHydrationWork work,
        string documentsRoot,
        CancellationToken cancellationToken)
    {
        var book = work.Book;
        var coverKey = GetCoverCacheKey(device, book);
        foreach (var ext in new[] { ".jpg", ".png" })
        {
            var existing = Path.Combine(_coverCacheDirectory, coverKey + ext);
            if (File.Exists(existing))
            {
                book.CoverPath = existing;
                return;
            }
        }

        if (device.Profile.UsesKindleThumbnails && !string.IsNullOrWhiteSpace(work.ThumbnailFileName))
        {
            var thumbnailName = Path.GetFileName(work.ThumbnailFileName.Trim());
            if (!string.IsNullOrWhiteSpace(thumbnailName))
            {
                try
                {
                    var thumbPath = ResolveWithinRoot(
                        device.RootPath,
                        Path.Combine("system", "thumbnails", thumbnailName),
                        device.RootPath);
                    if (File.Exists(thumbPath))
                    {
                        var coverPath = Path.Combine(_coverCacheDirectory, coverKey + ".jpg");
                        File.Copy(thumbPath, coverPath, overwrite: true);
                        book.CoverPath = coverPath;
                        return;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                }
            }
        }

        if (!work.HasEmbeddedCover) return;
        try
        {
            var source = ResolveWithinRoot(device.RootPath, book.RelativePath, documentsRoot);
            if (!File.Exists(source)) return;
            var metadata = await _metadata.ReadMetadataAsync(source, cancellationToken).ConfigureAwait(false);
            if (metadata.CoverBytes is not { Length: > 0 }) return;
            var extension = metadata.CoverExtension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? ".png"
                : ".jpg";
            var coverPath = Path.Combine(_coverCacheDirectory, coverKey + extension);
            await File.WriteAllBytesAsync(coverPath, metadata.CoverBytes, cancellationToken).ConfigureAwait(false);
            book.CoverPath = coverPath;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
        }
    }

    private static string GetCoverCacheKey(KindleDevice device, KindleBook book)
    {
        var identity = $"{device.Identity}\n{book.RelativePath}\n{book.Size}\n{book.ModifiedAt?.UtcTicks ?? 0}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
    }
}
