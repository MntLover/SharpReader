using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Platform.MacOS.Mtp;

namespace Libzora.Platform.MacOS;

/// <summary>
/// Detection and book scanning internals.
/// </summary>
public sealed partial class MtpKindleDeviceService : IKindleDeviceService, IDeviceAttachmentProbe
{
    private sealed record LocalAnnotationDatabase(
        string DatabaseRelativePath,
        string LocalPath,
        IReadOnlyList<string> SdrFolders);

    public async Task EjectAsync(KindleDevice device, CancellationToken cancellationToken = default)
    {
        // MTP sessions are opened per operation and released immediately, so
        // there is no mounted volume to unmount. Wait for any in-flight
        // transfer to finish and invalidate the detection cache so the sidebar
        // reflects the released PTP session instead of a stale device entry.
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            InvalidateDetectionCache();
        }
        finally
        {
            Gate.Release();
        }
    }

    private IReadOnlyList<KindleDevice> Detect(CancellationToken cancellationToken)
    {
        IReadOnlyList<MtpRawDevice> rawDevices;
        try
        {
            rawDevices = MtpDeviceSession.Detect();
        }
        catch (Exception exception) when (exception is DllNotFoundException
                                              or EntryPointNotFoundException
                                              or BadImageFormatException
                                              or TypeInitializationException)
        {
            // Debug builds and source checkouts do not bundle libmtp. MTP is an
            // optional transport on macOS, so treat a missing native library as
            // "no MTP devices" instead of turning device detection into an error
            // in the sidebar. Packaged builds ship the dylib next to the app.
            Debug.WriteLine($"MTP unavailable: {exception.Message}");
            return [];
        }

        var devices = new List<KindleDevice>();
        var observed = new List<(string Identity, string RootPath)>();
        foreach (var raw in rawDevices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (raw.VendorId != AmazonVendorId) continue;
            try
            {
                using var session = MtpDeviceSession.Open(raw);
                var identity = MtpDeviceIdentity.Describe(session.SerialNumber, session.Model);
                var rootPath = MtpDeviceIdentity.RootPath(raw);
                observed.Add((identity, rootPath));
                devices.Add(new KindleDevice
                {
                    Profile = ReaderDeviceProfiles.Kindle,
                    RootPath = rootPath,
                    VolumeSerial = identity,
                    Name = session.Model,
                    TotalBytes = session.PrimaryStorage.TotalBytes,
                    FreeBytes = session.PrimaryStorage.FreeBytes,
                    IsReady = true,
                    Transport = KindleTransport.Mtp
                });
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
#if DEBUG
                Console.Error.WriteLine(
                    $"MTP device {raw.VendorId:X4}:{raw.ProductId:X4} unavailable: {exception.Message}");
#endif
                Debug.WriteLine($"MTP device {raw.VendorId:X4}:{raw.ProductId:X4} unavailable: {exception.Message}");
            }
        }
        _attachmentTracker.Observe(observed);
        return devices;
    }

    private IReadOnlyList<KindleBook> Scan(
        KindleDevice device,
        IReadOnlyDictionary<string, KindleScanCacheEntry> cached,
        IProgress<KindleScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var session = OpenSession(device);
        var documents = device.Profile.BooksDirectory;
        var books = new List<KindleBook>();
        var discovered = new List<KindleBook>();
        var entriesByPath = new Dictionary<string, MtpEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in session.Enumerate(
                     documents,
                     (folder, depth) => !device.Profile.ShouldSkipBookDirectory(folder.Name, depth == 0)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.IsFolder || !device.Profile.IsBookPath(entry.RelativePath)) continue;
            entriesByPath[entry.RelativePath] = entry;
            var book = new KindleBook
            {
                RelativePath = entry.RelativePath,
                Format = Path.GetExtension(entry.Name).TrimStart('.').ToLowerInvariant(),
                Size = entry.Size,
                ModifiedAt = entry.ModifiedAt,
                IsManagedByLibzora = false
            };
            SetFallbackMetadata(book);
            books.Add(book);
            discovered.Add(CloneBook(book));
            if (books.Count == 1 || discovered.Count >= 16)
            {
                progress?.Report(new KindleScanProgress(KindleScanStage.Discovered, discovered.ToArray(), [], 0, 0));
                discovered.Clear();
            }
        }
        if (discovered.Count > 0)
            progress?.Report(new KindleScanProgress(KindleScanStage.Discovered, discovered.ToArray(), [], 0, 0));

        var stagingDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "mtp-scan", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);
        try
        {
            KindleDeviceIndexDocument? deviceIndex = null;
            if (device.Profile.SupportsRootIndex)
                deviceIndex = TryReadRootIndex(session, stagingDirectory, cancellationToken);
            var deviceIndexMap = KindleDeviceIndex.ToDictionary(deviceIndex, device.Profile.BooksDirectory);

            var entries = new List<KindleScanCacheEntry>(books.Count);
            var visible = new List<KindleBook>(books.Count);
            var coverPending = new List<CoverHydrationWork>();
            var pending = new List<KindleBook>();

            foreach (var book in books)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cacheKey = book.RelativePath.Replace('/', '\\').TrimStart('\\');
                var indexKey = KindleDeviceIndex.NormalizeKey(book.RelativePath, device.Profile.BooksDirectory);
                if (cached.TryGetValue(cacheKey, out var entry)
                    && entry.Matches(book.Size, book.ModifiedAt))
                {
                    if (IsLegacySkippedMetadata(entry.Size, entry.IsDictionary, entry.Sha256))
                    {
                        // Explicit local retry for legacy skipped metadata.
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
                    if (!string.IsNullOrWhiteSpace(indexed.Format))
                        book.Format = indexed.Format.Trim().ToLowerInvariant();
                    book.Sha256 = indexed.Sha256 ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(indexed.Title))
                        book.Title = indexed.Title.Trim();
                    if (!string.IsNullOrWhiteSpace(indexed.Authors))
                        book.Authors = indexed.Authors.Trim();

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
                            IsDictionary = true
                        });
                        continue;
                    }

                    book.CoverPath = FindCachedCoverByHash(book.Sha256);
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
                            IsDictionary = false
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

            foreach (var work in coverPending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HydrateCoverForMtp(session, device, work, entriesByPath, stagingDirectory, cancellationToken);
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
                    IsDictionary = false
                });
                progress?.Report(new KindleScanProgress(
                    KindleScanStage.Enriched,
                    [CloneBook(work.Book)],
                    [],
                    processed,
                    books.Count));
            }

            var changed = new List<KindleBook>(8);
            var removed = new List<string>(8);
            foreach (var book in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new KindleScanProgress(KindleScanStage.Enriched, [CloneBook(book)], [], processed, books.Count));
                var isDictionary = false;
                string? thumbnailFileName = null;
                try
                {
                    var remote = entriesByPath.TryGetValue(book.RelativePath, out var mapped)
                        ? mapped
                        : session.Find(book.RelativePath) ?? throw new FileNotFoundException("设备书籍不存在。", book.RelativePath);
                    var staged = Path.Combine(
                        stagingDirectory,
                        $"{Guid.NewGuid():N}{Path.GetExtension(book.FileName)}");
                    try
                    {
                        session.Download(remote, staged, cancellationToken: cancellationToken);
                        isDictionary = KindleBookClassifier.IsDictionaryAsync(staged, cancellationToken)
                            .GetAwaiter().GetResult();
                        if (!isDictionary)
                        {
                            book.Sha256 = Hashing.Sha256Async(staged, cancellationToken)
                                .GetAwaiter().GetResult();
                            var metadata = _metadata.ReadMetadataAsync(staged, cancellationToken)
                                .GetAwaiter().GetResult();
                            if (!string.IsNullOrWhiteSpace(metadata.Title)) book.Title = metadata.Title.Trim();
                            if (!string.IsNullOrWhiteSpace(metadata.Authors)) book.Authors = metadata.Authors.Trim();
                            if (device.Profile.UsesKindleThumbnails && IsKindleThumbnailFormat(book.Format))
                            {
                                thumbnailFileName = KindleThumbnailService
                                    .ReadThumbnailFileNameAsync(staged, cancellationToken)
                                    .GetAwaiter().GetResult();
                            }
                            book.CoverPath = WriteCover(book.Sha256, metadata);
                            // Sideloaded books often lack an embedded
                            // cover, but the device shelf thumbnail is
                            // still available next to the book.
                            if (string.IsNullOrWhiteSpace(book.CoverPath) && !string.IsNullOrWhiteSpace(thumbnailFileName))
                                book.CoverPath = TryDownloadThumbnailByName(
                                    session, book, thumbnailFileName, stagingDirectory, cancellationToken);
                        }
                    }
                    finally
                    {
                        TryDelete(staged);
                    }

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
                        IsDictionary = isDictionary
                    });
                    if (isDictionary)
                    {
                        visible.RemoveAll(candidate => candidate.RelativePath.Equals(
                            book.RelativePath,
                            StringComparison.OrdinalIgnoreCase));
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                }

                processed++;
                if (isDictionary) removed.Add(book.RelativePath);
                else changed.Add(CloneBook(book));
                if (changed.Count + removed.Count > 0)
                {
                    progress?.Report(new KindleScanProgress(
                        KindleScanStage.Enriched,
                        changed.ToArray(),
                        removed.ToArray(),
                        processed,
                        books.Count));
                    changed.Clear();
                    removed.Clear();
                }
            }

            try
            {
                _scanCache.ReplaceDeviceEntriesAsync(device.Identity, entries, cancellationToken)
                    .GetAwaiter().GetResult();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }

            if (device.Profile.SupportsRootIndex)
            {
                var (updatedIndex, indexChanged) = KindleDeviceIndex.BuildUpdated(
                    deviceIndex,
                    entries,
                    device.Profile.BooksDirectory,
                    books);
                if (indexChanged)
                    TryWriteRootIndex(session, updatedIndex, stagingDirectory, cancellationToken);
            }

            return visible;
        }
        finally
        {
            try { Directory.Delete(stagingDirectory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static KindleDeviceIndexDocument? TryReadRootIndex(
        MtpDeviceSession session,
        string stagingDirectory,
        CancellationToken cancellationToken)
    {
        var tempPath = Path.Combine(stagingDirectory, $"{Guid.NewGuid():N}-{KindleDeviceIndex.FileName}");
        try
        {
            var entry = session.Find(KindleDeviceIndex.FileName);
            if (entry is null || entry.IsFolder || entry.Size <= 0 || entry.Size > KindleDeviceIndex.MaximumIndexBytes)
                return null;
            session.Download(entry, tempPath, cancellationToken: cancellationToken);
            var json = File.ReadAllText(tempPath, Encoding.UTF8);
            return KindleDeviceIndex.TryParse(json);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryWriteRootIndex(
        MtpDeviceSession session,
        KindleDeviceIndexDocument document,
        string stagingDirectory,
        CancellationToken cancellationToken)
    {
        var tempPath = Path.Combine(stagingDirectory, $"{Guid.NewGuid():N}-{KindleDeviceIndex.FileName}");
        try
        {
            File.WriteAllText(tempPath, KindleDeviceIndex.Serialize(document), new UTF8Encoding(false));
            session.Upload(string.Empty, tempPath, KindleDeviceIndex.FileName, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private sealed record CoverHydrationWork(
        KindleBook Book,
        string? ThumbnailFileName,
        bool HasEmbeddedCover);

    private void HydrateCoverForMtp(
        MtpDeviceSession session,
        KindleDevice device,
        CoverHydrationWork work,
        IReadOnlyDictionary<string, MtpEntry> entriesByPath,
        string stagingDirectory,
        CancellationToken cancellationToken)
    {
        var book = work.Book;
        book.CoverPath = FindCachedCoverByHash(book.Sha256);
        if (book.CoverPath is not null) return;

        if (device.Profile.UsesKindleThumbnails && !string.IsNullOrWhiteSpace(work.ThumbnailFileName))
        {
            book.CoverPath = TryDownloadThumbnailByName(
                session, book, work.ThumbnailFileName, stagingDirectory, cancellationToken);
            if (book.CoverPath is not null) return;
        }

        if (!work.HasEmbeddedCover || book.Size <= 0)
            return;

        var staged = Path.Combine(stagingDirectory, $"{Guid.NewGuid():N}{Path.GetExtension(book.FileName)}");
        try
        {
            var remote = entriesByPath.TryGetValue(book.RelativePath, out var mapped)
                ? mapped
                : session.Find(book.RelativePath);
            if (remote is null) return;
            session.Download(remote, staged, cancellationToken: cancellationToken);
            var metadata = _metadata.ReadMetadataAsync(staged, cancellationToken).GetAwaiter().GetResult();
            book.CoverPath = WriteCover(book.Sha256, metadata);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
        }
        finally
        {
            TryDelete(staged);
        }
    }

    private static bool IsKindleThumbnailFormat(string? format) =>
        (format ?? string.Empty).Trim().ToLowerInvariant() is "azw3" or "mobi" or "azw" or "prc" or "kfx";
}
