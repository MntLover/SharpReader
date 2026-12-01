using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Platform.MacOS.Mtp;

namespace Libzora.Platform.MacOS;

/// <summary>
/// Sending, removing and exporting books.
/// </summary>
public sealed partial class MtpKindleDeviceService : IKindleDeviceService, IDeviceAttachmentProbe
{
    public Task<IReadOnlyList<KindleBook>> GetCachedBooksAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
        _scanCache.GetCachedBooksAsync(device.Identity, cancellationToken);

    // Enriched progress reports carry only the books changed in that batch
    // (at most eight), so the complete list is the scan's return value.
    public Task<IReadOnlyList<KindleBook>> ScanBooksAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
        ScanBooksProgressivelyAsync(device, progress: null, cancellationToken);

    public async Task<IReadOnlyList<KindleBook>> ScanBooksProgressivelyAsync(
        KindleDevice device,
        IProgress<KindleScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var identity = device.Identity;
        var cached = await _scanCache.GetDeviceEntriesAsync(identity, cancellationToken).ConfigureAwait(false);

        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Scan(device, cached, progress, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task SendBookAsync(
        KindleDevice device,
        BookFile bookFile,
        string sourcePath,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? coverOverridePath = null)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("书籍源文件不存在。", sourcePath);
        string? convertedDirectory = null;
        try
        {
            if (DeviceTransferPolicy.RequiresKindleConversion(device.Profile, bookFile))
            {
                convertedDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "mtp-send", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(convertedDirectory);
                var displayTitle = Path.GetFileNameWithoutExtension(sourcePath);
                var convertedPath = Path.Combine(
                    convertedDirectory,
                    KindleTransferPolicy.CreateSafeFileName(displayTitle, ".azw3"));
                await _formatConverter.ConvertAsync(
                    sourcePath,
                    convertedPath,
                    cancellationToken: cancellationToken,
                    metadata: new FormatConversionMetadata(displayTitle, string.Empty, coverOverridePath));
                bookFile = new BookFile
                {
                    Id = bookFile.Id,
                    BookId = bookFile.BookId,
                    Format = "azw3",
                    RelativePath = Path.GetFileName(convertedPath),
                    Size = new FileInfo(convertedPath).Length,
                    Sha256 = await Hashing.Sha256Async(convertedPath, cancellationToken).ConfigureAwait(false)
                };
                sourcePath = convertedPath;
            }

            if (!device.Profile.SupportsBookFile(sourcePath))
                throw new NotSupportedException(UiText.Get("当前设备不支持此书籍格式。"));

            // The filesystem transports refuse to replace a device copy when
            // the source no longer matches the hash recorded at import. MTP
            // previously only compared sizes, so same-length corruption could
            // overwrite a valid device copy.
            if (!string.IsNullOrWhiteSpace(bookFile.Sha256))
            {
                var sourceHash = await Hashing.Sha256Async(sourcePath, cancellationToken).ConfigureAwait(false);
                if (!sourceHash.Equals(bookFile.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("书籍文件校验失败，源文件可能已损坏。请重新导入后再发送。");
            }

            var fileName = KindleTransferPolicy.CreateSafeFileName(
                Path.GetFileNameWithoutExtension(sourcePath),
                Path.GetExtension(sourcePath),
                bookFile.Id);
            var total = new FileInfo(sourcePath).Length;
            // Kindle bookshelves use the EXTH ASIN/CDE pair for cover names.
            // Books without an ASIN simply have no device thumbnail.
            var thumbnail = device.Profile.UsesKindleThumbnails
                ? await KindleThumbnailService.CreateAsync(
                    sourcePath, _metadata, cancellationToken, coverOverridePath).ConfigureAwait(false)
                : null;

            var uploadedEntry = await WithSessionAsync(device, session =>
            {
                var folder = session.EnsureDirectory(device.Profile.BooksDirectory);
                var bookPath = $"{folder.RelativePath}/{fileName}";
                var isNewBook = session.Find(bookPath) is null;
                session.Upload(
                    folder.RelativePath,
                    sourcePath,
                    fileName,
                    (sent, size) => progress?.Report(new TransferProgress(sent, size, "正在发送到设备")),
                    cancellationToken);
                if (thumbnail is not null)
                {
                    progress?.Report(new TransferProgress(total, total, "正在同步设备书架封面"));
                    UploadThumbnail(session, thumbnail, cancellationToken);
                }
                if (isNewBook)
                    DeleteSidecarFolder(session, device.Profile.BooksDirectory, fileName);
                return session.Find(bookPath);
            }, cancellationToken).ConfigureAwait(false);

            // Pre-populate the scan cache from the local source file we just
            // uploaded so the next device refresh shows its cover immediately
            // without downloading the entire book back over USB MTP.
            if (uploadedEntry is not null)
            {
                try
                {
                    var sha256 = !string.IsNullOrWhiteSpace(bookFile.Sha256)
                        ? bookFile.Sha256
                        : await Hashing.Sha256Async(sourcePath, cancellationToken).ConfigureAwait(false);
                    var metadata = await _metadata.ReadMetadataAsync(sourcePath, cancellationToken).ConfigureAwait(false);
                    var coverPath = WriteCover(sha256, metadata);
                    if (string.IsNullOrWhiteSpace(coverPath) && !string.IsNullOrWhiteSpace(coverOverridePath) && File.Exists(coverOverridePath))
                    {
                        var overrideBytes = await File.ReadAllBytesAsync(coverOverridePath, cancellationToken).ConfigureAwait(false);
                        coverPath = WriteCover(sha256, new BookMetadata
                        {
                            CoverBytes = overrideBytes,
                            CoverExtension = Path.GetExtension(coverOverridePath)
                        });
                    }
                    var fallbackTitle = Path.GetFileNameWithoutExtension(fileName);
                    var scanEntry = new KindleScanCacheEntry
                    {
                        DeviceIdentity = device.Identity,
                        RelativePath = uploadedEntry.RelativePath,
                        Size = uploadedEntry.Size > 0 ? uploadedEntry.Size : total,
                        ModifiedAt = uploadedEntry.ModifiedAt,
                        Format = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant(),
                        Sha256 = sha256,
                        Title = string.IsNullOrWhiteSpace(metadata.Title) ? fallbackTitle : metadata.Title.Trim(),
                        Authors = metadata.Authors?.Trim() ?? string.Empty,
                        CoverPath = coverPath,
                        ThumbnailFileName = thumbnail?.FileName,
                        HasEmbeddedCover = !string.IsNullOrWhiteSpace(coverPath),
                        IsDictionary = false
                    };
                    await _scanCache.UpsertDeviceEntryAsync(scanEntry, cancellationToken).ConfigureAwait(false);
                    await KindleAnnotationBookTextCache.TryPrepopulateFromFileAsync(
                        _paths,
                        device,
                        new KindleBook
                        {
                            RelativePath = scanEntry.RelativePath,
                            Size = scanEntry.Size,
                            ModifiedAt = scanEntry.ModifiedAt,
                            Format = scanEntry.Format,
                            Sha256 = scanEntry.Sha256,
                            Title = scanEntry.Title,
                            Authors = scanEntry.Authors
                        },
                        sourcePath,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Debug.WriteLine($"Pre-caching uploaded MTP book failed: {exception.Message}");
                }
            }
            progress?.Report(new TransferProgress(total, total, "已发送"));
        }
        finally
        {
            if (convertedDirectory is not null)
            {
                try { Directory.Delete(convertedDirectory, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public async Task RemoveBookAsync(KindleDevice device, KindleBook book, CancellationToken cancellationToken = default)
    {
        if (!device.Profile.IsBookPath(book.RelativePath))
            throw new InvalidOperationException(UiText.Get("设备书籍路径无效。"));
        var result = await RemoveBooksAsync(device, [book], cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.Failures.TryGetValue(book, out var error))
            throw new KindleBookRemovalException(result, new IOException(error));
    }

    public async Task<KindleBookRemovalResult> RemoveBooksAsync(
        KindleDevice device,
        IReadOnlyList<KindleBook> books,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (books.Count == 0)
            return new KindleBookRemovalResult([], new Dictionary<KindleBook, string>());

        var invalid = books.Where(book => !device.Profile.IsBookPath(book.RelativePath)).ToArray();
        var valid = books.Where(book => device.Profile.IsBookPath(book.RelativePath)).ToArray();
        var removed = new List<KindleBook>(books.Count);
        var failures = new Dictionary<KindleBook, string>();
        foreach (var book in invalid)
            failures[book] = UiText.Get("设备书籍路径无效。");

        try
        {
            if (valid.Length > 0)
            {
                await WithSessionAsync(device, session =>
                {
                    // Resolve entries and sidecars before deleting so every lookup in the
                    // same folder reuses the cached MTP directory listing.
                    var targets = new List<(KindleBook Book, MtpEntry? Entry, MtpEntry? Sidecar)>(valid.Length);
                    foreach (var book in valid)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var entry = session.Find(book.RelativePath);
                        MtpEntry? sidecar = null;
                        if (entry is not null)
                        {
                            var separator = entry.RelativePath.LastIndexOf('/');
                            var directory = separator > 0 ? entry.RelativePath[..separator] : string.Empty;
                            sidecar = FindSidecarFolder(session, directory, entry.Name);
                        }
                        targets.Add((book, entry, sidecar));
                    }

                    var processed = invalid.Length;
                    foreach (var (book, entry, sidecar) in targets)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            if (entry is null)
                                throw new FileNotFoundException("设备书籍不存在。", book.RelativePath);
                            session.Delete(entry);
                            // The book removal is committed even if sidecar cleanup fails.
                            removed.Add(book);
                            if (sidecar is not null)
                                session.DeleteTree(sidecar);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            failures[book] = exception.Message;
                        }
                        processed++;
                        progress?.Report(new TransferProgress(processed, books.Count, book.Title));
                    }
                    return true;
                }, cancellationToken).ConfigureAwait(false);
            }

            if (removed.Count > 0)
                await _scanCache.RemoveDeviceEntriesAsync(device.Identity,
                    removed.Select(item => item.RelativePath), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (removed.Count > 0)
        {
            // Cancellation or a later session failure must still invalidate committed removals.
            try
            {
                await _scanCache.RemoveDeviceEntriesAsync(device.Identity,
                    removed.Select(item => item.RelativePath), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception cacheException)
            {
                Debug.WriteLine($"Updating removed MTP book cache failed: {cacheException.Message}");
            }
            foreach (var book in books.Where(book => !removed.Contains(book) && !failures.ContainsKey(book)))
                failures[book] = exception.Message;
            if (failures.Count == 0) failures[removed[^1]] = exception.Message;
            throw new KindleBookRemovalException(new(removed, failures), exception);
        }

        return new KindleBookRemovalResult(removed, failures);
    }

    private static MtpEntry? FindSidecarFolder(MtpDeviceSession session, string directory, string fileName)
    {
        var sidecarName = Path.ChangeExtension(fileName, ".sdr");
        var sidecarPath = string.IsNullOrEmpty(directory) ? sidecarName : $"{directory}/{sidecarName}";
        return session.Find(sidecarPath) is { IsFolder: true } sidecar ? sidecar : null;
    }

    public async Task<string> ExportBookAsync(
        KindleDevice device,
        KindleBook book,
        string destinationDirectory,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!device.Profile.IsBookPath(book.RelativePath))
            throw new InvalidOperationException(UiText.Get("设备书籍路径无效。"));
        var destinationRoot = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(destinationRoot);
        var destination = UniqueDestination(destinationRoot, SafeFileName(book.FileName));
        var temporary = destination + ".libzora-part";
        try
        {
            await WithSessionAsync(device, session =>
            {
                var entry = session.Find(book.RelativePath)
                    ?? throw new FileNotFoundException("设备书籍不存在。", book.RelativePath);
                session.Download(entry, temporary,
                    (sent, total) => progress?.Report(new TransferProgress(sent, total, "正在导出")),
                    cancellationToken);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, destination, overwrite: true);
            return destination;
        }
        finally
        {
            TryDelete(temporary);
        }
    }
}
