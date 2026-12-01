using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Platform.Common;

/// <summary>
/// Sending, removing and exporting books.
/// </summary>
public sealed partial class MassStorageKindleDeviceService : IKindleDeviceService
{
    public async Task SendBookAsync(
        KindleDevice device,
        BookFile bookFile,
        string sourcePath,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? coverOverridePath = null)
    {
        EnsureMassStorage(device);
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("书籍源文件不存在。", sourcePath);
        string? convertedDirectory = null;
        try
        {
            if (DeviceTransferPolicy.RequiresKindleConversion(device.Profile, bookFile))
            {
                convertedDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "usb-send", Guid.NewGuid().ToString("N"));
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
                var convertedInfo = new FileInfo(convertedPath);
                bookFile = new BookFile
                {
                    Id = bookFile.Id,
                    BookId = bookFile.BookId,
                    Format = "azw3",
                    RelativePath = Path.GetFileName(convertedPath),
                    Size = convertedInfo.Length,
                    Sha256 = await Hashing.Sha256Async(convertedPath, cancellationToken)
                };
                sourcePath = convertedPath;
            }

        if (!device.Profile.SupportsBookFile(sourcePath))
            throw new NotSupportedException(UiText.Get("当前设备不支持此书籍格式。"));
        var documents = GetDocumentsRoot(device);
        Directory.CreateDirectory(documents);
        var fileName = KindleTransferPolicy.CreateSafeFileName(
            Path.GetFileNameWithoutExtension(sourcePath),
            Path.GetExtension(sourcePath),
            bookFile.Id);
        // Re-sending a book replaces the existing copy instead of creating a
        // "title (2).azw3" duplicate, so updated covers and metadata actually
        // reach the book's existing Kindle entry.
        var destination = Path.Combine(documents, fileName);
        var temporary = destination + ".libzora-part";
        try
        {
            var total = new FileInfo(sourcePath).Length;
            await CopyAsync(sourcePath, temporary, total, progress, cancellationToken);
            var hash = await Hashing.Sha256Async(temporary, cancellationToken);
            if (!string.IsNullOrWhiteSpace(bookFile.Sha256)
                && !hash.Equals(bookFile.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("传输校验失败，设备上的文件未被替换。");
            if (!File.Exists(destination)) KindleReadingState.DeleteForRemovedBook(destination);
            await MoveFileAsync(temporary, destination, overwrite: true, cancellationToken);

            var thumbnail = device.Profile.UsesKindleThumbnails
                ? await KindleThumbnailService.CreateAsync(sourcePath, _metadata, cancellationToken, coverOverridePath)
                : null;
            if (thumbnail is not null)
                await WriteThumbnailAsync(device, thumbnail, cancellationToken);

            var destInfo = new FileInfo(destination);
            await PrepopulateSentBookCacheAsync(
                device,
                Path.GetRelativePath(device.RootPath, destination),
                destInfo.Length,
                destInfo.LastWriteTimeUtc,
                sourcePath,
                hash,
                thumbnail,
                coverOverridePath,
                cancellationToken);
        }
        finally
        {
            TryDelete(temporary);
        }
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
        if (!device.Profile.IsBookPath(book.RelativePath)) throw new InvalidOperationException(UiText.Get("设备书籍路径无效。"));
        EnsureMassStorage(device);
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolveWithinRoot(device.RootPath, book.RelativePath, GetDocumentsRoot(device));
        RejectLink(path);
        if (!File.Exists(path)) throw new FileNotFoundException("设备书籍不存在。", book.RelativePath);
        // Remove the book first. A failed or locked book file must not take
        // the reading state down with it: the .sdr is only cleared once the
        // book is actually gone, so a failed removal leaves the book usable.
        File.Delete(path);
        // The book is already gone. A stale or link-shaped .sdr must not turn
        // a successful removal into an error the user cannot act on.
        try
        {
            KindleReadingState.DeleteForRemovedBook(path);
        }
        catch (IOException exception)
        {
            System.Diagnostics.Debug.WriteLine($"Reading state could not be removed: {exception.Message}");
        }
        catch (UnauthorizedAccessException exception)
        {
            System.Diagnostics.Debug.WriteLine($"Reading state could not be removed: {exception.Message}");
        }
        await TryRemoveScanCacheEntryAsync(device, book.RelativePath);
        await Task.CompletedTask;
    }

    private async Task TryRemoveScanCacheEntryAsync(KindleDevice device, string relativePath)
    {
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

            await _scanCache.UpsertDeviceEntryAsync(new KindleScanCacheEntry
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
                ThumbnailFileName = thumbnail?.FileName,
                HasEmbeddedCover = !string.IsNullOrWhiteSpace(book.CoverPath),
                IsDictionary = false,
                LargeMetadataAttempted = true
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
        }
    }

    public async Task<string> ExportBookAsync(
        KindleDevice device,
        KindleBook book,
        string destinationDirectory,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!device.Profile.IsBookPath(book.RelativePath)) throw new InvalidOperationException(UiText.Get("设备书籍路径无效。"));
        EnsureMassStorage(device);
        var source = ResolveWithinRoot(device.RootPath, book.RelativePath, GetDocumentsRoot(device));
        RejectLink(source);
        if (!File.Exists(source)) throw new FileNotFoundException("设备书籍不存在。", book.RelativePath);
        var destinationRoot = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(destinationRoot);
        var destination = GetUniqueDestination(destinationRoot, SafeFileName(book.FileName));
        var temporary = destination + ".libzora-part";
        try
        {
            await CopyAsync(source, temporary, new FileInfo(source).Length, progress, cancellationToken, "正在导出");
            await MoveFileAsync(temporary, destination, overwrite: true, cancellationToken);
            return destination;
        }
        finally
        {
            TryDelete(temporary);
        }
    }
}
