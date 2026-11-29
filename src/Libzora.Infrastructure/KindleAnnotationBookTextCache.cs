using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Libzora.Core;

namespace Libzora.Infrastructure;

/// <summary>Shared, bounded cache backed by optional disk persistence. Write plans always bypass cached reads.</summary>
internal sealed class KindleAnnotationBookTextCache
{
    private const long MaximumBytes = 128L * 1024 * 1024;
    private const int MaximumEntries = 2048;
    private const int MaximumDiskEntries = 512;
    private const long MaximumDiskBytes = 64L * 1024 * 1024;
    private const int MaximumPersistedTextBytes = 32 * 1024 * 1024;
    private const int DiskFormatVersion = 1;
    private static readonly byte[] DiskMagic = "LZK1"u8.ToArray();

    private readonly string? _cacheDirectory;
    private readonly object _gate = new();
    private readonly Dictionary<string, ReadResult> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KindleRawBookText> _identities = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();
    private readonly Dictionary<string, TaskCompletionSource<ReadResult>> _reads = new(StringComparer.Ordinal);
    private long _bytes;

    internal KindleAnnotationBookTextCache(string? cacheDirectory = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory) ? null : cacheDirectory;
    }

    internal static string GetCacheDirectory(AppPaths paths) =>
        Path.Combine(paths.ReaderCache, "kindle-book-text");

    internal sealed record ReadResult(KindleRawBookText? Text, bool PermanentFailure = false);

    internal static bool IsSupported(KindleBook book) => book.Format.ToLowerInvariant() is "azw3" or "mobi" or "azw" or "prc";

    // Size alone is never evidence that an edition is unchanged.
    internal static string? Stamp(KindleDevice device, KindleBook book) =>
        book.ModifiedAt is null && string.IsNullOrWhiteSpace(book.Sha256) ? null : Hash(new[]
        {
            device.Identity, book.RelativePath.Replace('\\', '/').TrimStart('/').ToUpperInvariant(),
            book.Format.ToLowerInvariant(), book.Size.ToString(CultureInfo.InvariantCulture),
            (book.ModifiedAt?.UtcTicks ?? 0).ToString(CultureInfo.InvariantCulture), book.Sha256.ToUpperInvariant()
        });

    internal static string Hash(IEnumerable<string> values) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));

    internal bool TryGetIdentity(string? stamp, out KindleRawBookText identity)
    {
        if (stamp is null)
        {
            identity = null!;
            return false;
        }
        lock (_gate)
        {
            if (_identities.TryGetValue(stamp, out var found))
            {
                identity = found;
                return true;
            }
        }
        if (TryLoadFromDisk(stamp) is { Text: { } diskText } diskResult)
        {
            StoreInMemory(stamp, diskResult);
            identity = new([], diskText.Encoding, diskText.PalmName, diskText.Asin, diskText.UniqueId, diskText.Title, diskText.Author);
            return true;
        }
        identity = null!;
        return false;
    }

    internal void ClearFailures()
    {
        lock (_gate)
        {
            foreach (var key in _texts.Where(pair => pair.Value.PermanentFailure).Select(pair => pair.Key).ToArray())
            {
                _texts.Remove(key);
                _order.Remove(key);
            }
        }
    }

    internal static async Task TryPrepopulateFromFileAsync(
        AppPaths paths,
        KindleDevice device,
        KindleBook book,
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported(book) || string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return;
        var stamp = Stamp(device, book);
        if (stamp is null) return;
        var cacheDirectory = GetCacheDirectory(paths);
        if (File.Exists(DiskCachePath(cacheDirectory, stamp))) return;
        try
        {
            var text = await KindleBookTextService.ReadAsync(sourcePath, cancellationToken).ConfigureAwait(false);
            WriteToDisk(cacheDirectory, stamp, text);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
        }
    }

    internal async Task<ReadResult> ReadAsync(
        KindleDevice device, KindleBook book, IKindleDeviceService kindle,
        bool allowCachedText, CancellationToken cancellationToken,
        IProgress<KindleAnnotationSyncProgress>? progress = null,
        string? localFallbackPath = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported(book) || book.Size > 512L * 1024 * 1024) return new(null, true);
        var stamp = Stamp(device, book);
        // Unversioned files only share an in-flight read, never a completed result.
        var key = stamp ?? Hash(new[] { device.Identity, book.RelativePath, book.Format, book.Size.ToString(CultureInfo.InvariantCulture) });
        TaskCompletionSource<ReadResult>? owner = null;
        Task<ReadResult>? pending = null;
        if (allowCachedText)
        {
            lock (_gate)
            {
                if (stamp is not null && _texts.TryGetValue(stamp, out var cached))
                {
                    _order.Remove(stamp);
                    _order.AddLast(stamp);
                    return cached;
                }
                if (_reads.TryGetValue(key, out var active)) pending = active.Task;
                else
                {
                    owner = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    _reads[key] = owner;
                }
            }
            if (pending is not null) return await pending.WaitAsync(cancellationToken);
        }
        try
        {
            if (allowCachedText && stamp is not null && TryLoadFromDisk(stamp) is { Text: not null } diskCached)
            {
                StoreInMemory(stamp, diskCached);
                owner?.TrySetResult(diskCached);
                return diskCached;
            }
            var result = allowCachedText && !string.IsNullOrWhiteSpace(localFallbackPath)
                ? await ReadLocalOrFreshAsync(device, book, kindle, localFallbackPath, cancellationToken, progress)
                : await ReadFreshAsync(device, book, kindle, cancellationToken, progress);
            cancellationToken.ThrowIfCancellationRequested();
            if (stamp is not null) Store(stamp, result);
            owner?.TrySetResult(result);
            return result;
        }
        catch (OperationCanceledException)
        {
            owner?.TrySetCanceled(cancellationToken);
            throw;
        }
        catch (Exception exception)
        {
            owner?.TrySetException(exception);
            // Observe failures even if this request had no followers.
            if (owner is not null) _ = owner.Task.Exception;
            throw;
        }
        finally
        {
            if (owner is not null)
                lock (_gate) _reads.Remove(key);
        }
    }

    private void Store(string stamp, ReadResult result)
    {
        StoreInMemory(stamp, result);
        if (_cacheDirectory is not null && result.Text is { } text)
            WriteToDisk(_cacheDirectory, stamp, text);
    }

    private void StoreInMemory(string stamp, ReadResult result)
    {
        lock (_gate)
        {
            if (result.Text is { } text)
            {
                _identities[stamp] = new([], text.Encoding, text.PalmName, text.Asin, text.UniqueId, text.Title, text.Author);
                while (_identities.Count > MaximumEntries) _identities.Remove(_identities.Keys.First());
            }
            if (_texts.Remove(stamp, out var old)) _bytes -= Size(old);
            _order.Remove(stamp);
            if (result.Text is null && !result.PermanentFailure || Size(result) > MaximumBytes / 4) return;
            _texts[stamp] = result;
            _order.AddLast(stamp);
            _bytes += Size(result);
            while ((_bytes > MaximumBytes || _texts.Count > MaximumEntries) && _order.First is { } first)
            {
                _order.RemoveFirst();
                if (_texts.Remove(first.Value, out var evicted)) _bytes -= Size(evicted);
            }
        }
    }

    private static long Size(ReadResult result) => result.Text is { } text
        ? text.Text.LongLength + (text.UnassembledText?.LongLength ?? 0) : 0;

    private static async Task<ReadResult> ReadLocalOrFreshAsync(
        KindleDevice device, KindleBook book, IKindleDeviceService kindle,
        string localPath, CancellationToken cancellationToken,
        IProgress<KindleAnnotationSyncProgress>? progress)
    {
        try
        {
            if (File.Exists(localPath)
                && !string.IsNullOrWhiteSpace(book.Sha256)
                && (book.Size <= 0 || new FileInfo(localPath).Length == book.Size)
                && string.Equals(await Hashing.Sha256Async(localPath, cancellationToken), book.Sha256, StringComparison.OrdinalIgnoreCase))
                return new(await KindleBookTextService.ReadAsync(localPath, cancellationToken));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
        }
        return await ReadFreshAsync(device, book, kindle, cancellationToken, progress);
    }

    private static async Task<ReadResult> ReadFreshAsync(
        KindleDevice device, KindleBook book, IKindleDeviceService kindle,
        CancellationToken cancellationToken, IProgress<KindleAnnotationSyncProgress>? progress)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Libzora", "annotation-book", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = await kindle.ExportBookAsync(device, book, directory,
                progress is null ? null : new KindleAnnotationTransferProgress(progress, KindleAnnotationSyncStage.ReadingBook, book.Title),
                cancellationToken);
            return new(await KindleBookTextService.ReadAsync(path, cancellationToken));
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return new(null, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
        {
            return new(null);
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string DiskCachePath(string cacheDirectory, string stamp) =>
        Path.Combine(cacheDirectory, stamp + ".bin.gz");

    private ReadResult? TryLoadFromDisk(string stamp)
    {
        if (_cacheDirectory is null) return null;
        var path = DiskCachePath(_cacheDirectory, stamp);
        if (!File.Exists(path)) return null;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip, Encoding.UTF8);
            var magic = reader.ReadBytes(DiskMagic.Length);
            if (!magic.AsSpan().SequenceEqual(DiskMagic)) return null;
            if (reader.ReadInt32() != DiskFormatVersion) return null;
            var codePage = reader.ReadInt32();
            Encoding encoding = codePage switch
            {
                65001 => new UTF8Encoding(false, true),
                1252 => Encoding.GetEncoding(1252),
                _ => throw new InvalidDataException()
            };
            var palmName = reader.ReadString();
            var asin = reader.ReadBoolean() ? reader.ReadString() : null;
            var uniqueId = reader.ReadUInt32();
            var title = reader.ReadString();
            var author = reader.ReadString();
            var textLength = reader.ReadInt32();
            if (textLength < 0 || textLength > MaximumPersistedTextBytes) return null;
            var textBytes = reader.ReadBytes(textLength);
            if (textBytes.Length != textLength) return null;
            var unassembledLength = reader.ReadInt32();
            byte[]? unassembledBytes = null;
            if (unassembledLength >= 0)
            {
                if (unassembledLength > MaximumPersistedTextBytes) return null;
                unassembledBytes = reader.ReadBytes(unassembledLength);
                if (unassembledBytes.Length != unassembledLength) return null;
            }
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            return new(new KindleRawBookText(textBytes, encoding, palmName, asin, uniqueId, title, author, unassembledBytes));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
    }

    private static void WriteToDisk(string cacheDirectory, string stamp, KindleRawBookText text)
    {
        if (text.Text.Length > MaximumPersistedTextBytes || (text.UnassembledText?.Length ?? 0) > MaximumPersistedTextBytes)
            return;
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            var path = DiskCachePath(cacheDirectory, stamp);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
                using (var writer = new BinaryWriter(gzip, Encoding.UTF8))
                {
                    writer.Write(DiskMagic);
                    writer.Write(DiskFormatVersion);
                    writer.Write(text.Encoding.CodePage);
                    writer.Write(text.PalmName);
                    writer.Write(text.Asin is not null);
                    if (text.Asin is not null) writer.Write(text.Asin);
                    writer.Write(text.UniqueId);
                    writer.Write(text.Title);
                    writer.Write(text.Author);
                    writer.Write(text.Text.Length);
                    writer.Write(text.Text);
                    writer.Write(text.UnassembledText?.Length ?? -1);
                    if (text.UnassembledText is not null) writer.Write(text.UnassembledText);
                }
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            PruneDiskCache(cacheDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void PruneDiskCache(string cacheDirectory)
    {
        var files = new DirectoryInfo(cacheDirectory).GetFiles("*.bin.gz");
        if (files.Length <= MaximumDiskEntries && files.Sum(file => file.Length) <= MaximumDiskBytes) return;
        var ordered = files.OrderByDescending(file => file.LastAccessTimeUtc).ThenByDescending(file => file.LastWriteTimeUtc).ToArray();
        long keptBytes = 0;
        for (var index = 0; index < ordered.Length; index++)
        {
            var entry = ordered[index];
            if (index < MaximumDiskEntries && keptBytes + entry.Length <= MaximumDiskBytes)
            {
                keptBytes += entry.Length;
                continue;
            }
            try { entry.Delete(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
