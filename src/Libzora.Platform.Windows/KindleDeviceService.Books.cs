using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Platform.Windows;

/// <summary>
/// Book scanning, caches, covers and sidecars.
/// </summary>
public sealed partial class KindleDeviceService : IKindleDeviceService, IDeviceAttachmentProbe
{

    public Task<IReadOnlyList<KindleBook>> ScanBooksAsync(
        KindleDevice device,
        CancellationToken cancellationToken = default) =>
        ScanBooksProgressivelyAsync(device, progress: null, cancellationToken);

    public Task<IReadOnlyList<KindleBook>> GetCachedBooksAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
        _scanCache?.GetCachedBooksAsync(device.Identity, cancellationToken) ?? Task.FromResult<IReadOnlyList<KindleBook>>([]);

    public async Task<IReadOnlyList<KindleBook>> ScanBooksProgressivelyAsync(
        KindleDevice device,
        IProgress<KindleScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var objectIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var discovered = new List<KindleBook>();
        var discoveryStarted = false;
        void ReportDiscovered(KindleBook book)
        {
            SetFallbackMetadata(book);
            discovered.Add(CloneBook(book));
            if (discoveryStarted && discovered.Count < 16) return;
            progress?.Report(new KindleScanProgress(KindleScanStage.Discovered, discovered.ToArray(), [], 0, 0));
            discovered.Clear();
            discoveryStarted = true;
        }

        WpdNativeSession? nativeSession = null;
        try
        {
            IReadOnlyList<KindleBook> enumerated;
            if (device.Transport == KindleTransport.Wpd)
            {
                enumerated = await Task.Run(() =>
                {
                    var supportedExtensions = device.Profile.BookFormats
                        .Select(format => "." + format)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        nativeSession = new WpdNativeSession(device);
                        return nativeSession.ScanBooks(device, supportedExtensions, cancellationToken, objectIds, ReportDiscovered);
                    }
                    catch (Exception exception) when (exception is COMException or InvalidCastException)
                    {
                        nativeSession?.Dispose();
                        nativeSession = null;
                        objectIds.Clear();
                        return WpdKindleAccess.ScanBooks(
                            device,
                            supportedExtensions,
                            cancellationToken,
                            objectIds,
                            ReportDiscovered);
                    }
                }, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                enumerated = await Task.Run(
                    () => EnumerateMassStorageBooks(device, cancellationToken, ReportDiscovered),
                    cancellationToken).ConfigureAwait(false);
            }

            if (discovered.Count > 0)
                progress?.Report(new KindleScanProgress(KindleScanStage.Discovered, discovered.ToArray(), [], 0, 0));
            foreach (var book in enumerated) SetFallbackMetadata(book);

            var cachedEntries = _scanCache is null
                ? new Dictionary<string, KindleScanCacheEntry>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, KindleScanCacheEntry>(
                    await _scanCache.GetDeviceEntriesAsync(device.Identity, cancellationToken),
                    StringComparer.OrdinalIgnoreCase);

            KindleDeviceIndexDocument? deviceIndex = null;
            if (device.Profile.SupportsRootIndex)
            {
                if (device.Transport == KindleTransport.Wpd)
                {
                    if (nativeSession is not null)
                    {
                        var indexText = await Task.Run(
                            () => nativeSession.TryReadRootFileText(
                                KindleDeviceIndex.FileName,
                                KindleDeviceIndex.MaximumIndexBytes,
                                cancellationToken),
                            cancellationToken).ConfigureAwait(false);
                        deviceIndex = KindleDeviceIndex.TryParse(indexText);
                    }
                }
                else
                {
                    deviceIndex = await Task.Run(
                        () => KindleDeviceIndex.TryRead(device.RootPath),
                        cancellationToken).ConfigureAwait(false);
                }
            }
            var deviceIndexMap = KindleDeviceIndex.ToDictionary(deviceIndex, device.Profile.BooksDirectory);

            var currentEntries = new List<KindleScanCacheEntry>(enumerated.Count);
            var visibleBooks = new List<KindleBook>(enumerated.Count);
            var coverPending = new List<CoverHydrationWork>();
            var pending = new List<KindleBook>();

            foreach (var book in enumerated)
            {
                var key = NormalizeDevicePath(book.RelativePath);
                var indexKey = KindleDeviceIndex.NormalizeKey(book.RelativePath, device.Profile.BooksDirectory);
                if (cachedEntries.TryGetValue(key, out var cached)
                    && cached.Matches(book.Size, book.ModifiedAt))
                {
                    if (NeedsLargeWpdBookRescan(device, book, cached.Sha256, cached.IsDictionary))
                    {
                        // Explicit local retry (e.g. legacy large-book cache without hash):
                        // do not short-circuit via the device-root index.
                        visibleBooks.Add(book);
                        pending.Add(book);
                        continue;
                    }

                    ApplyCachedBook(book, cached);
                    if (cached.IsDictionary)
                    {
                        currentEntries.Add(cached);
                        continue;
                    }

                    var needsCoverHydration = cached.CoverPath is not null
                        ? !File.Exists(cached.CoverPath)
                        : cached.HasEmbeddedCover || !string.IsNullOrWhiteSpace(cached.ThumbnailFileName);
                    if (!needsCoverHydration)
                    {
                        currentEntries.Add(cached);
                        visibleBooks.Add(book);
                        continue;
                    }

                    var thumbName = cached.ThumbnailFileName;
                    if (string.IsNullOrWhiteSpace(thumbName)
                        && deviceIndexMap.TryGetValue(indexKey, out var indexedForThumb)
                        && indexedForThumb.Matches(book.Size, book.ModifiedAt))
                    {
                        thumbName = indexedForThumb.ThumbnailFileName;
                    }

                    visibleBooks.Add(book);
                    coverPending.Add(new CoverHydrationWork(
                        book,
                        thumbName,
                        HasEmbeddedCover: cached.HasEmbeddedCover || !string.IsNullOrWhiteSpace(cached.CoverPath)));
                    continue;
                }

                if (deviceIndexMap.TryGetValue(indexKey, out var indexed)
                    && indexed.Matches(book.Size, book.ModifiedAt)
                    && (indexed.IsDictionary || !string.IsNullOrWhiteSpace(indexed.Sha256)))
                {
                    ApplyIndexedMetadataOnly(device, book, indexed);
                    if (indexed.IsDictionary)
                    {
                        currentEntries.Add(CreateCacheEntry(
                            device, book, isDictionary: true, indexed.ThumbnailFileName, hasEmbeddedCover: false));
                        continue;
                    }

                    if (book.CoverPath is not null
                        || (string.IsNullOrWhiteSpace(indexed.ThumbnailFileName) && !indexed.HasEmbeddedCover))
                    {
                        currentEntries.Add(CreateCacheEntry(
                            device, book, isDictionary: false, indexed.ThumbnailFileName, indexed.HasEmbeddedCover));
                        visibleBooks.Add(book);
                        continue;
                    }

                    visibleBooks.Add(book);
                    coverPending.Add(new CoverHydrationWork(book, indexed.ThumbnailFileName, indexed.HasEmbeddedCover));
                    continue;
                }

                visibleBooks.Add(book);
                pending.Add(book);
            }

            var processed = enumerated.Count - pending.Count - coverPending.Count;
            progress?.Report(new KindleScanProgress(
                KindleScanStage.Enumerated,
                visibleBooks.Select(CloneBook).ToArray(),
                [],
                processed,
                enumerated.Count));

            var wpdDisconnected = false;
            if (coverPending.Count > 0)
            {
                (processed, wpdDisconnected) = await HydratePendingCoversAsync(
                    device,
                    coverPending,
                    objectIds,
                    nativeSession,
                    currentEntries,
                    processed,
                    enumerated.Count,
                    progress,
                    cancellationToken).ConfigureAwait(false);
            }

            if (!wpdDisconnected && pending.Count > 0)
            {
                if (device.Transport == KindleTransport.Wpd)
                {
                    wpdDisconnected = await EnrichPendingWpdAsync(
                        device,
                        pending,
                        objectIds,
                        nativeSession,
                        visibleBooks,
                        currentEntries,
                        processed,
                        enumerated.Count,
                        progress,
                        cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await EnrichPendingMassStorageAsync(
                        device,
                        pending,
                        visibleBooks,
                        currentEntries,
                        processed,
                        enumerated.Count,
                        progress,
                        cancellationToken).ConfigureAwait(false);
                }
            }

            if (_scanCache is not null)
            {
                try
                {
                    await _scanCache.ReplaceDeviceEntriesAsync(device.Identity, currentEntries, cancellationToken)
                        .WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
                }
                catch (TimeoutException)
                {
                    // The cache write must never block the scan result.
                }
            }

            if (device.Profile.SupportsRootIndex && !wpdDisconnected)
            {
                var (updatedIndex, changed) = KindleDeviceIndex.BuildUpdated(
                    deviceIndex,
                    currentEntries,
                    device.Profile.BooksDirectory,
                    enumerated);
                if (changed)
                {
                    var serialized = KindleDeviceIndex.Serialize(updatedIndex);
                    if (device.Transport == KindleTransport.Wpd)
                    {
                        if (nativeSession is not null)
                        {
                            await Task.Run(
                                () => nativeSession.TryWriteRootFileText(
                                    KindleDeviceIndex.FileName,
                                    serialized,
                                    cancellationToken),
                                cancellationToken).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        await Task.Run(
                            () => KindleDeviceIndex.TryWriteMassStorage(device.RootPath, updatedIndex),
                            cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            return visibleBooks;
        }
        finally
        {
            nativeSession?.Dispose();
        }
    }

    private async Task<(int Processed, bool WpdDisconnected)> HydratePendingCoversAsync(
        KindleDevice device,
        List<CoverHydrationWork> coverPending,
        Dictionary<string, string> objectIds,
        WpdNativeSession? nativeSession,
        List<KindleScanCacheEntry> currentEntries,
        int processed,
        int totalCount,
        IProgress<KindleScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        WpdKindleAccess.WpdSession? wpdSession = null;
        var wpdDisconnected = false;
        try
        {
            if (device.Transport == KindleTransport.Wpd && nativeSession is null)
                wpdSession = new WpdKindleAccess.WpdSession(device);

            foreach (var work in coverPending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                objectIds.TryGetValue(work.Book.RelativePath, out var objectId);
                var disconnected = await Task.Run(
                    () => TryHydrateCoverAsync(device, work, objectId, nativeSession, wpdSession, cancellationToken),
                    cancellationToken).ConfigureAwait(false);

                processed++;
                if (!disconnected)
                {
                    var hydratedCover = !string.IsNullOrWhiteSpace(work.Book.CoverPath);
                    currentEntries.Add(CreateCacheEntry(
                        device,
                        work.Book,
                        isDictionary: false,
                        hydratedCover ? work.ThumbnailFileName : null,
                        hasEmbeddedCover: hydratedCover));
                }
                progress?.Report(new KindleScanProgress(
                    KindleScanStage.Enriched,
                    [CloneBook(work.Book)],
                    [],
                    processed,
                    totalCount));
                if (disconnected)
                {
                    wpdDisconnected = true;
                    break;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or COMException)
        {
            wpdDisconnected = device.Transport == KindleTransport.Wpd;
        }
        finally
        {
            wpdSession?.Dispose();
        }
        return (processed, wpdDisconnected);
    }

    private async Task<bool> EnrichPendingWpdAsync(
        KindleDevice device,
        List<KindleBook> pending,
        Dictionary<string, string> objectIds,
        WpdNativeSession? nativeSession,
        List<KindleBook> visibleBooks,
        List<KindleScanCacheEntry> currentEntries,
        int processed,
        int totalCount,
        IProgress<KindleScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        WpdKindleAccess.WpdSession? wpdSession = null;
        var wpdDisconnected = false;
        try
        {
            if (nativeSession is null && pending.Count > 0)
                wpdSession = new WpdKindleAccess.WpdSession(device);

            foreach (var book in pending)
            {
                var stopWpdEnrichment = false;
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new KindleScanProgress(
                    KindleScanStage.Enriched, [CloneBook(book)], [], processed, totalCount));
                var isDictionary = false;
                string? thumbnailFileName = null;
                var cacheable = true;
                using var enrichmentTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                // Large MTP books need more time to transfer than small ones.
                var timeoutSeconds = Math.Clamp(45d * Math.Max(1d, (double)book.Size / MaximumMetadataFileSize), 45d, 1800d);
                enrichmentTimeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    await Task.Run(async () =>
                    {
                        objectIds.TryGetValue(book.RelativePath, out var objectId);
                        (isDictionary, thumbnailFileName) = await EnrichWpdBookCoreAsync(
                            device, book, wpdSession, nativeSession, enrichmentTimeout.Token, objectId);
                    }, cancellationToken);
                }
                catch (OperationCanceledException) when (
                    enrichmentTimeout.IsCancellationRequested
                    && !cancellationToken.IsCancellationRequested)
                {
                    cacheable = false;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException or COMException)
                {
                    cacheable = false;
                    stopWpdEnrichment = true;
                    wpdDisconnected = true;
                }

                if (book.Size > MaximumMetadataFileSize
                    && IsWpdMetadataFormat(book.Format) && string.IsNullOrWhiteSpace(book.Sha256))
                    cacheable = false;
                processed++;
                if (cacheable)
                {
                    currentEntries.Add(CreateCacheEntry(
                        device,
                        book,
                        isDictionary,
                        thumbnailFileName,
                        hasEmbeddedCover: !isDictionary && !string.IsNullOrWhiteSpace(book.CoverPath)));
                }
                if (isDictionary)
                {
                    visibleBooks.RemoveAll(candidate => candidate.RelativePath.Equals(
                        book.RelativePath,
                        StringComparison.OrdinalIgnoreCase));
                    progress?.Report(new KindleScanProgress(
                        KindleScanStage.Enriched, [], [book.RelativePath], processed, totalCount));
                }
                else
                {
                    progress?.Report(new KindleScanProgress(
                        KindleScanStage.Enriched, [CloneBook(book)], [], processed, totalCount));
                }
                if (stopWpdEnrichment) break;
            }
        }
        finally
        {
            wpdSession?.Dispose();
        }
        return wpdDisconnected;
    }

    private async Task EnrichPendingMassStorageAsync(
        KindleDevice device,
        List<KindleBook> pending,
        List<KindleBook> visibleBooks,
        List<KindleScanCacheEntry> currentEntries,
        int initialProcessed,
        int totalCount,
        IProgress<KindleScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var gate = new SemaphoreSlim(2);
        var sync = new object();
        var processed = initialProcessed;
        var tasks = pending.Select(async book =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var isDictionary = false;
                string? thumbnailFileName = null;
                var cacheable = true;
                using var enrichmentTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                enrichmentTimeout.CancelAfter(TimeSpan.FromSeconds(45));
                try
                {
                    var path = Path.GetFullPath(Path.Combine(device.RootPath, book.RelativePath));
                    isDictionary = await KindleBookClassifier.IsDictionaryAsync(path, enrichmentTimeout.Token).ConfigureAwait(false);
                    if (!isDictionary)
                    {
                        book.Sha256 = await Hashing.Sha256Async(path, enrichmentTimeout.Token).ConfigureAwait(false);
                        thumbnailFileName = await EnrichBookAsync(device, book, path, enrichmentTimeout.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (
                    enrichmentTimeout.IsCancellationRequested
                    && !cancellationToken.IsCancellationRequested)
                {
                    cacheable = false;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException)
                {
                    cacheable = false;
                }

                KindleScanProgress report;
                lock (sync)
                {
                    processed++;
                    if (cacheable)
                        currentEntries.Add(CreateCacheEntry(
                            device,
                            book,
                            isDictionary,
                            thumbnailFileName,
                            hasEmbeddedCover: !isDictionary && !string.IsNullOrWhiteSpace(book.CoverPath)));
                    if (isDictionary)
                    {
                        visibleBooks.RemoveAll(candidate => candidate.RelativePath.Equals(
                            book.RelativePath,
                            StringComparison.OrdinalIgnoreCase));
                        report = new KindleScanProgress(
                            KindleScanStage.Enriched, [], [book.RelativePath], processed, totalCount);
                    }
                    else
                    {
                        report = new KindleScanProgress(
                            KindleScanStage.Enriched, [CloneBook(book)], [], processed, totalCount);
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

    private static IReadOnlyList<KindleBook> EnumerateMassStorageBooks(
        KindleDevice device,
        CancellationToken cancellationToken,
        Action<KindleBook>? onBookFound = null)
    {
        if (!Directory.Exists(device.RootPath))
            throw new IOException("设备已断开，请重新连接并解锁设备后重试。");
        var documents = GetDocumentsRoot(device);
        if (!Directory.Exists(documents)) return [];

        var books = new List<KindleBook>();
        var directories = new Stack<(string Path, int Depth)>();
        directories.Push((documents, 0));

        while (directories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (currentDir, depth) = directories.Pop();
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateFileSystemEntries(currentDir);
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var entryPath in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var attributes = File.GetAttributes(entryPath);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var name = Path.GetFileName(entryPath);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (!device.Profile.ShouldSkipBookDirectory(name, depth == 0))
                            directories.Push((entryPath, depth + 1));
                        continue;
                    }

                    var documentsRelativePath = Path.GetRelativePath(documents, entryPath);
                    if (!device.Profile.IsBookPath(documentsRelativePath)) continue;

                    var info = new FileInfo(entryPath);
                    var book = new KindleBook
                    {
                        RelativePath = Path.GetRelativePath(device.RootPath, entryPath),
                        Format = Path.GetExtension(entryPath).TrimStart('.').ToLowerInvariant(),
                        Size = info.Length,
                        ModifiedAt = info.LastWriteTimeUtc,
                        IsManagedByLibzora = false
                    };
                    books.Add(book);
                    onBookFound?.Invoke(book);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        return books;
    }

    private static bool IsWpdMetadataFormat(string format) =>
        format is "epub" or "pdf" or "mobi" or "azw" or "azw3" or "kfx";

    internal static bool NeedsLargeWpdBookRescan(KindleDevice device, KindleBook book, string? sha256, bool isDictionary) =>
        device.Transport == KindleTransport.Wpd && book.Size > MaximumMetadataFileSize
        && IsWpdMetadataFormat(book.Format) && !isDictionary && string.IsNullOrWhiteSpace(sha256);

    internal async Task<bool> EnrichWpdBookAsync(
        KindleDevice device,
        KindleBook book,
        WpdKindleAccess.WpdSession? session,
        CancellationToken cancellationToken,
        string? objectId = null)
    {
        var (isDictionary, _) = await EnrichWpdBookCoreAsync(
            device, book, session, nativeSession: null, cancellationToken, objectId);
        return isDictionary;
    }

    private async Task<(bool IsDictionary, string? ThumbnailFileName)> EnrichWpdBookCoreAsync(
        KindleDevice device,
        KindleBook book,
        WpdKindleAccess.WpdSession? session,
        WpdNativeSession? nativeSession,
        CancellationToken cancellationToken,
        string? objectId = null)
    {
        SetFallbackMetadata(book);
        if (_coverCacheDirectory is null || book.Size <= 0) return (false, null);
        if (!IsWpdMetadataFormat(book.Format)) return (false, null);
        // A sidecar from a previous scan already owns the hash, title,
        // authors and cover for this exact size+mtime. Skip the MTP copy.
        if (TryApplyCachedWpdMetadata(device, book, out var cachedIsDictionary, out var cachedThumbnail))
            return (cachedIsDictionary, cachedThumbnail);
        var cachedCover = FindCachedCover(device, book);

        var stagingDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "metadata", Guid.NewGuid().ToString("N"));
        string? thumbnailName = null;
        try
        {
            string localPath;
            if (nativeSession is not null && !string.IsNullOrWhiteSpace(objectId))
            {
                Directory.CreateDirectory(stagingDirectory);
                localPath = Path.Combine(stagingDirectory, Path.GetFileName(book.FileName));
                nativeSession.CopyObjectToLocal(objectId, localPath, book.Size, cancellationToken);
            }
            else if (session is not null)
            {
                localPath = WpdKindleAccess.CopyBookToLocal(session, device, book, stagingDirectory, cancellationToken, objectId);
            }
            else
            {
                localPath = await Task.Run(
                    () => WpdKindleAccess.CopyBookToLocal(device, book, stagingDirectory, cancellationToken),
                    cancellationToken);
            }

            book.Sha256 = await Hashing.Sha256Async(localPath, cancellationToken);
            var isDictionary = await KindleBookClassifier.IsDictionaryAsync(localPath, cancellationToken);
            if (isDictionary)
            {
                WriteWpdSidecar(device, book, isDictionary: true, thumbnailFileName: null);
                return (true, null);
            }
            if (device.Profile.UsesKindleThumbnails && IsKindleThumbnailFormat(book.Format))
                thumbnailName = await KindleThumbnailService.ReadThumbnailFileNameAsync(localPath, cancellationToken);

            if (cachedCover is not null)
            {
                book.CoverPath = cachedCover;
                WriteWpdSidecar(device, book, isDictionary: false, thumbnailName);
                return (false, thumbnailName);
            }

            var enrichedThumb = await EnrichBookAsync(device, book, localPath, cancellationToken);
            thumbnailName ??= enrichedThumb;
            if (device.Profile.UsesKindleThumbnails && string.IsNullOrWhiteSpace(book.CoverPath))
            {
                thumbnailName ??= await KindleThumbnailService.ReadThumbnailFileNameAsync(localPath, cancellationToken);
                if (!string.IsNullOrWhiteSpace(thumbnailName))
                {
                    var coverPath = Path.Combine(_coverCacheDirectory, GetCoverCacheKey(device, book) + ".jpg");
                    if (nativeSession is not null)
                    {
                        if (nativeSession.TryCopyThumbnailToLocal(thumbnailName, coverPath, cancellationToken))
                            book.CoverPath = coverPath;
                    }
                    else
                    {
                        var thumbnailPath = session is not null
                            ? WpdKindleAccess.CopyStorageFileToLocal(
                                session, device, $@"system\thumbnails\{thumbnailName}", stagingDirectory, cancellationToken)
                            : WpdKindleAccess.CopyStorageFileToLocal(
                                device, $@"system\thumbnails\{thumbnailName}", stagingDirectory, cancellationToken);
                        File.Copy(thumbnailPath, coverPath, overwrite: true);
                        book.CoverPath = coverPath;
                    }
                }
            }
            WriteWpdSidecar(device, book, isDictionary: false, thumbnailName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException or COMException)
        {
            // A missing cover must not hide an otherwise readable device book.
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return (false, thumbnailName);
    }

    private async Task<string?> EnrichBookAsync(
        KindleDevice device,
        KindleBook book,
        string sourcePath,
        CancellationToken cancellationToken)
    {
        SetFallbackMetadata(book);
        string? thumbnailName = null;
        try
        {
            var metadata = await _metadata.ReadMetadataAsync(sourcePath, cancellationToken);
            if (!string.IsNullOrWhiteSpace(metadata.Title)) book.Title = metadata.Title.Trim();
            if (!string.IsNullOrWhiteSpace(metadata.Authors)) book.Authors = metadata.Authors.Trim();
            var coverBytes = metadata.CoverBytes;
            var coverExtension = metadata.CoverExtension;
            if (device.Profile.UsesKindleThumbnails && IsKindleThumbnailFormat(book.Format))
            {
                thumbnailName = await KindleThumbnailService.ReadThumbnailFileNameAsync(sourcePath, cancellationToken);
                if (coverBytes is not { Length: > 0 }
                    && device.Transport == KindleTransport.MassStorage
                    && !string.IsNullOrWhiteSpace(thumbnailName))
                {
                    var deviceRoot = Path.GetFullPath(device.RootPath);
                    var thumbDir = Path.Combine(deviceRoot, "system", "thumbnails");
                    var thumbPath = Path.GetFullPath(Path.Combine(thumbDir, thumbnailName));
                    EnsureUnderRoot(thumbPath, thumbDir);
                    if (File.Exists(thumbPath) && (File.GetAttributes(thumbPath) & FileAttributes.ReparsePoint) == 0)
                    {
                        coverBytes = await File.ReadAllBytesAsync(thumbPath, cancellationToken);
                        coverExtension = ".jpg";
                    }
                }
            }

            if (coverBytes is { Length: > 0 } && _coverCacheDirectory is not null)
            {
                var extension = coverExtension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                    ? ".png"
                    : ".jpg";
                var coverPath = Path.Combine(_coverCacheDirectory, GetCoverCacheKey(device, book) + extension);
                await File.WriteAllBytesAsync(coverPath, coverBytes, cancellationToken);
                book.CoverPath = coverPath;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            // File metadata is best effort; filename, format and size remain available.
        }
        return thumbnailName;
    }

    private static bool IsKindleThumbnailFormat(string? format) =>
        (format ?? string.Empty).Trim().ToLowerInvariant() is "azw3" or "mobi" or "azw" or "prc" or "kfx";
}
