using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Platform.Windows;

/// <summary>
/// Device scan caches, cover lookups, WPD sidecars and device-root index hydration.
/// </summary>
public sealed partial class KindleDeviceService : IKindleDeviceService, IDeviceAttachmentProbe
{
    private const long MaximumWpdEmbeddedCoverFallbackBytes = 32L * 1024 * 1024;

    private sealed record CoverHydrationWork(
        KindleBook Book,
        string? ThumbnailFileName,
        bool HasEmbeddedCover);

    private void ApplyIndexedMetadataOnly(
        KindleDevice device,
        KindleBook book,
        KindleDeviceIndexEntry indexed)
    {
        if (!string.IsNullOrWhiteSpace(indexed.Format))
            book.Format = indexed.Format.Trim().ToLowerInvariant();
        book.Sha256 = indexed.Sha256 ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(indexed.Title))
            book.Title = indexed.Title.Trim();
        if (!string.IsNullOrWhiteSpace(indexed.Authors))
            book.Authors = indexed.Authors.Trim();
        book.CoverPath = FindCachedCover(device, book);
    }

    private async Task<bool> TryHydrateCoverAsync(
        KindleDevice device,
        CoverHydrationWork work,
        string? objectId,
        WpdNativeSession? nativeSession,
        WpdKindleAccess.WpdSession? wpdSession,
        CancellationToken cancellationToken)
    {
        var book = work.Book;
        if (_coverCacheDirectory is null) return false;
        book.CoverPath = FindCachedCover(device, book);
        if (book.CoverPath is not null) return false;

        if (device.Profile.UsesKindleThumbnails && !string.IsNullOrWhiteSpace(work.ThumbnailFileName))
        {
            var thumbnailName = Path.GetFileName(work.ThumbnailFileName.Trim());
            if (!string.IsNullOrWhiteSpace(thumbnailName))
            {
                var coverPath = Path.Combine(_coverCacheDirectory, GetCoverCacheKey(device, book) + ".jpg");
                try
                {
                    if (device.Transport == KindleTransport.Wpd)
                    {
                        if (nativeSession is not null)
                        {
                            if (nativeSession.TryCopyThumbnailToLocal(thumbnailName, coverPath, cancellationToken))
                            {
                                book.CoverPath = coverPath;
                                return false;
                            }
                        }
                        else if (wpdSession is not null)
                        {
                            var stagingDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "thumb-cache", Guid.NewGuid().ToString("N"));
                            try
                            {
                                var copied = WpdKindleAccess.CopyStorageFileToLocal(
                                    wpdSession, device, $@"system\thumbnails\{thumbnailName}", stagingDirectory, cancellationToken);
                                File.Copy(copied, coverPath, overwrite: true);
                                book.CoverPath = coverPath;
                                return false;
                            }
                            finally
                            {
                                try { if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true); }
                                catch (IOException) { }
                                catch (UnauthorizedAccessException) { }
                            }
                        }
                    }
                    else
                    {
                        var deviceRoot = Path.GetFullPath(device.RootPath);
                        var thumbDir = Path.Combine(deviceRoot, "system", "thumbnails");
                        var sourceThumb = Path.GetFullPath(Path.Combine(thumbDir, thumbnailName));
                        EnsureUnderRoot(sourceThumb, thumbDir);
                        if (File.Exists(sourceThumb) && (File.GetAttributes(sourceThumb) & FileAttributes.ReparsePoint) == 0)
                        {
                            File.Copy(sourceThumb, coverPath, overwrite: true);
                            book.CoverPath = coverPath;
                            return false;
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException or COMException or TimeoutException)
                {
                    if (device.Transport == KindleTransport.Wpd) return true;
                }
                catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException)
                {
                }
            }
        }

        if (!work.HasEmbeddedCover) return false;
        if (device.Transport == KindleTransport.Wpd)
        {
            if (book.Size <= 0 || book.Size > MaximumWpdEmbeddedCoverFallbackBytes || !IsWpdMetadataFormat(book.Format))
                return false;

            var stagingDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "cover-fallback", Guid.NewGuid().ToString("N"));
            try
            {
                string localPath;
                if (nativeSession is not null && !string.IsNullOrWhiteSpace(objectId))
                {
                    Directory.CreateDirectory(stagingDirectory);
                    localPath = Path.Combine(stagingDirectory, Path.GetFileName(book.FileName));
                    nativeSession.CopyObjectToLocal(objectId, localPath, book.Size, cancellationToken);
                }
                else if (wpdSession is not null)
                {
                    localPath = WpdKindleAccess.CopyBookToLocal(wpdSession, device, book, stagingDirectory, cancellationToken, objectId);
                }
                else
                {
                    localPath = await Task.Run(
                        () => WpdKindleAccess.CopyBookToLocal(device, book, stagingDirectory, cancellationToken),
                        cancellationToken);
                }
                await TryExtractEmbeddedCoverOnlyAsync(device, book, localPath, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or COMException or TimeoutException)
            {
                return true;
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidDataException)
            {
            }
            finally
            {
                try { if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return false;
        }

        try
        {
            var path = Path.GetFullPath(Path.Combine(device.RootPath, book.RelativePath));
            EnsureUnderRoot(path, GetDocumentsRoot(device));
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                await TryExtractEmbeddedCoverOnlyAsync(device, book, path, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
        }
        return false;
    }

    private async Task TryExtractEmbeddedCoverOnlyAsync(
        KindleDevice device,
        KindleBook book,
        string sourcePath,
        CancellationToken cancellationToken)
    {
        if (_coverCacheDirectory is null) return;
        var metadata = await _metadata.ReadMetadataAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        if (metadata.CoverBytes is not { Length: > 0 }) return;
        var extension = metadata.CoverExtension.Equals(".png", StringComparison.OrdinalIgnoreCase)
            ? ".png"
            : ".jpg";
        var coverPath = Path.Combine(_coverCacheDirectory, GetCoverCacheKey(device, book) + extension);
        await File.WriteAllBytesAsync(coverPath, metadata.CoverBytes, cancellationToken).ConfigureAwait(false);
        book.CoverPath = coverPath;
    }

    private static void ApplyCachedBook(KindleBook book, KindleScanCacheEntry cached)
    {
        book.Format = cached.Format;
        book.Sha256 = cached.Sha256;
        book.Title = cached.Title;
        book.Authors = cached.Authors;
        book.CoverPath = cached.CoverPath is not null && File.Exists(cached.CoverPath)
            ? cached.CoverPath
            : null;
    }

    private static KindleScanCacheEntry CreateCacheEntry(
        KindleDevice device,
        KindleBook book,
        bool isDictionary,
        string? thumbnailFileName = null,
        bool hasEmbeddedCover = false) => new()
    {
        DeviceIdentity = device.Identity,
        RelativePath = book.RelativePath,
        Size = book.Size,
        ModifiedAt = book.ModifiedAt,
        Format = book.Format,
        Sha256 = book.Sha256,
        Title = book.Title,
        Authors = book.Authors,
        CoverPath = book.CoverPath,
        ThumbnailFileName = thumbnailFileName,
        HasEmbeddedCover = !isDictionary && (hasEmbeddedCover || !string.IsNullOrWhiteSpace(book.CoverPath)),
        IsDictionary = isDictionary
    };

    private static KindleBook CloneBook(KindleBook book) => new()
    {
        RelativePath = book.RelativePath,
        Title = book.Title,
        Authors = book.Authors,
        Format = book.Format,
        Size = book.Size,
        Sha256 = book.Sha256,
        CoverPath = book.CoverPath,
        ModifiedAt = book.ModifiedAt,
        IsManagedByLibzora = book.IsManagedByLibzora
    };

    private static string NormalizeDevicePath(string path) => path.Replace('/', '\\').TrimStart('\\');

    private async Task TryRemoveScanCacheEntryAsync(KindleDevice device, string relativePath)
    {
        if (_scanCache is null) return;
        try
        {
            await _scanCache.RemoveDeviceEntriesAsync(device.Identity, [relativePath], CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task PrepopulateSentBookCacheAsync(
        KindleDevice device,
        string relativePath,
        long size,
        DateTimeOffset? modifiedAt,
        string sourcePath,
        string? knownSha256,
        KindleThumbnail? thumbnail,
        string? coverOverridePath,
        CancellationToken cancellationToken)
    {
        if (_scanCache is null) return;
        try
        {
            var format = Path.GetExtension(relativePath).TrimStart('.').ToLowerInvariant();
            var sha256 = !string.IsNullOrWhiteSpace(knownSha256)
                ? knownSha256
                : await Hashing.Sha256Async(sourcePath, cancellationToken);
            var metadata = await _metadata.ReadMetadataAsync(sourcePath, cancellationToken);
            var book = new KindleBook
            {
                RelativePath = relativePath,
                Size = size,
                ModifiedAt = modifiedAt,
                Format = format,
                Sha256 = sha256
            };
            SetFallbackMetadata(book);
            if (!string.IsNullOrWhiteSpace(metadata.Title)) book.Title = metadata.Title.Trim();
            if (!string.IsNullOrWhiteSpace(metadata.Authors)) book.Authors = metadata.Authors.Trim();

            if (_coverCacheDirectory is not null)
            {
                byte[]? coverBytes = null;
                var coverExtension = ".jpg";
                if (!string.IsNullOrWhiteSpace(coverOverridePath) && File.Exists(coverOverridePath))
                {
                    coverBytes = await File.ReadAllBytesAsync(coverOverridePath, cancellationToken);
                    coverExtension = Path.GetExtension(coverOverridePath).Equals(".png", StringComparison.OrdinalIgnoreCase)
                        ? ".png"
                        : ".jpg";
                }
                else if (metadata.CoverBytes is { Length: > 0 })
                {
                    coverBytes = metadata.CoverBytes;
                    coverExtension = metadata.CoverExtension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                        ? ".png"
                        : ".jpg";
                }
                else if (thumbnail is { JpegBytes.Length: > 0 })
                {
                    coverBytes = thumbnail.JpegBytes;
                    coverExtension = ".jpg";
                }

                if (coverBytes is { Length: > 0 })
                {
                    var coverPath = Path.Combine(_coverCacheDirectory, GetCoverCacheKey(device, book) + coverExtension);
                    await File.WriteAllBytesAsync(coverPath, coverBytes, cancellationToken);
                    book.CoverPath = coverPath;
                }
            }

            if (device.Transport == KindleTransport.Wpd)
                WriteWpdSidecar(device, book, isDictionary: false, thumbnail?.FileName);

            await _scanCache.UpsertDeviceEntryAsync(
                CreateCacheEntry(
                    device,
                    book,
                    isDictionary: false,
                    thumbnail?.FileName,
                    hasEmbeddedCover: !string.IsNullOrWhiteSpace(book.CoverPath)),
                cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
        }
    }

    private string? FindCachedCover(KindleDevice device, KindleBook book)
    {
        if (_coverCacheDirectory is null) return null;
        var key = GetCoverCacheKey(device, book);
        foreach (var extension in new[] { ".jpg", ".png" })
        {
            var path = Path.Combine(_coverCacheDirectory, key + extension);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static string GetCoverCacheKey(KindleDevice device, KindleBook book)
    {
        var identity = $"{device.Identity}\n{book.RelativePath}\n{book.Size}\n{book.ModifiedAt?.UtcTicks ?? 0}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
    }

    private sealed class WpdBookSidecar
    {
        public string? Sha256 { get; set; }
        public string? Title { get; set; }
        public string? Authors { get; set; }
        public string? ThumbnailFileName { get; set; }
        public bool IsDictionary { get; set; }
    }

    private string? GetWpdSidecarPath(KindleDevice device, KindleBook book) =>
        _coverCacheDirectory is null
            ? null
            : Path.Combine(_coverCacheDirectory, GetCoverCacheKey(device, book) + ".meta.json");

    private bool TryApplyCachedWpdMetadata(
        KindleDevice device,
        KindleBook book,
        out bool isDictionary,
        out string? thumbnailFileName)
    {
        isDictionary = false;
        thumbnailFileName = null;
        var path = GetWpdSidecarPath(device, book);
        if (path is null || !File.Exists(path)) return false;
        try
        {
            var sidecar = JsonSerializer.Deserialize<WpdBookSidecar>(File.ReadAllText(path));
            if (sidecar is null || string.IsNullOrWhiteSpace(sidecar.Sha256)) return false;
            book.Sha256 = sidecar.Sha256;
            if (!string.IsNullOrWhiteSpace(sidecar.Title)) book.Title = sidecar.Title.Trim();
            if (!string.IsNullOrWhiteSpace(sidecar.Authors)) book.Authors = sidecar.Authors.Trim();
            book.CoverPath = FindCachedCover(device, book);
            isDictionary = sidecar.IsDictionary;
            thumbnailFileName = sidecar.ThumbnailFileName;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private void WriteWpdSidecar(KindleDevice device, KindleBook book, bool isDictionary, string? thumbnailFileName)
    {
        var path = GetWpdSidecarPath(device, book);
        if (path is null) return;
        try
        {
            var sidecar = new WpdBookSidecar
            {
                Sha256 = book.Sha256,
                Title = book.Title,
                Authors = book.Authors,
                ThumbnailFileName = thumbnailFileName,
                IsDictionary = isDictionary
            };
            File.WriteAllText(path, JsonSerializer.Serialize(sidecar));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The sidecar only accelerates the next scan.
        }
    }

    private static void SetFallbackMetadata(KindleBook book)
    {
        var fileName = Path.GetFileNameWithoutExtension(book.RelativePath);
        var identifierSeparator = fileName.LastIndexOf('_');
        if (identifierSeparator > 0)
        {
            var suffix = fileName[(identifierSeparator + 1)..];
            if (suffix.Length == 32 && suffix.All(Uri.IsHexDigit)) fileName = fileName[..identifierSeparator];
        }
        book.Title = fileName.Replace('_', ' ').Trim();
        book.Authors = "未知作者";
    }
}
