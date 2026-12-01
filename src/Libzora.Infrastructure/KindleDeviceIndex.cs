using System.Text;
using System.Text.Json;
using Libzora.Core;

namespace Libzora.Infrastructure;

internal sealed class KindleDeviceIndexDocument
{
    public int Version { get; set; } = KindleDeviceIndex.CurrentVersion;
    public string DeviceId { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
    public List<KindleDeviceIndexEntry> Entries { get; set; } = [];
}

internal sealed class KindleDeviceIndexEntry
{
    public string RelativePath { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public string Format { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Authors { get; set; } = string.Empty;
    public string? ThumbnailFileName { get; set; }
    public bool HasEmbeddedCover { get; set; }
    public bool IsDictionary { get; set; }

    public bool Matches(long size, DateTimeOffset? modifiedAt)
    {
        if (Size != size) return false;
        if (ModifiedAt is null || modifiedAt is null) return ModifiedAt is null && modifiedAt is null;
        var delta = Math.Abs((ModifiedAt.Value - modifiedAt.Value).TotalSeconds);
        if (delta <= 2.5) return true;
        // Windows WPD Shell projection double-shifts local-to-UTC relative to
        // macOS libmtp and MassStorage, and FAT32 / DST / timezone switches also
        // shift wall-clock timestamps by multiples of 15 minutes (up to 28h).
        if (delta <= 28d * 3600d + 2.5)
        {
            var remainder = delta % 900d;
            return Math.Min(remainder, 900d - remainder) <= 2.5;
        }
        return false;
    }
}

/// <summary>
/// Lightweight, privacy-safe metadata index stored at the root of Kindle devices
/// so cross-machine and cold-start scans can skip downloading whole books.
/// </summary>
internal static class KindleDeviceIndex
{
    public const string FileName = "libzora-index.json";
    public const int CurrentVersion = 1;
    public const long MaximumIndexBytes = 8L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static string NormalizeKey(string? relativePath, string? booksDirectory)
    {
        var path = NormalizeSlashes(relativePath);
        if (path.Length == 0) return string.Empty;
        var booksPrefix = NormalizeSlashes(booksDirectory);
        if (booksPrefix.Length == 0) return path;
        if (path.Equals(booksPrefix, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(booksPrefix + "/", StringComparison.OrdinalIgnoreCase))
            return path;
        return $"{booksPrefix}/{path}";
    }

    public static KindleDeviceIndexDocument? TryRead(string deviceRootPath)
    {
        if (string.IsNullOrWhiteSpace(deviceRootPath)) return null;
        try
        {
            var root = Path.GetFullPath(deviceRootPath);
            if (!Directory.Exists(root) || IsReparsePoint(root)) return null;
            var path = Path.GetFullPath(Path.Combine(root, FileName));
            if (!IsDirectlyUnderRoot(path, root) || !File.Exists(path) || IsReparsePoint(path)) return null;
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumIndexBytes) return null;
            var json = File.ReadAllText(path, Encoding.UTF8);
            return TryParse(json);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    public static KindleDeviceIndexDocument? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var document = JsonSerializer.Deserialize<KindleDeviceIndexDocument>(json, JsonOptions);
            if (document is null || document.Version != CurrentVersion || document.Entries is null)
                return null;
            return document;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static Dictionary<string, KindleDeviceIndexEntry> ToDictionary(
        KindleDeviceIndexDocument? document,
        string? booksDirectory)
    {
        var map = new Dictionary<string, KindleDeviceIndexEntry>(StringComparer.OrdinalIgnoreCase);
        if (document?.Entries is null) return map;
        foreach (var entry in document.Entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.RelativePath)) continue;
            var key = NormalizeKey(entry.RelativePath, booksDirectory);
            if (key.Length == 0) continue;
            map[key] = entry;
        }
        return map;
    }

    public static (KindleDeviceIndexDocument Document, bool Changed) BuildUpdated(
        KindleDeviceIndexDocument? existing,
        IEnumerable<KindleScanCacheEntry> currentEntries,
        string? booksDirectory,
        IEnumerable<KindleBook>? enumeratedBooks = null)
    {
        ArgumentNullException.ThrowIfNull(currentEntries);
        var deduped = new Dictionary<string, KindleDeviceIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in currentEntries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.RelativePath)) continue;
            if (!entry.IsDictionary && string.IsNullOrWhiteSpace(entry.Sha256)) continue;
            var key = NormalizeKey(entry.RelativePath, booksDirectory);
            if (key.Length == 0) continue;
            deduped[key] = new KindleDeviceIndexEntry
            {
                RelativePath = key,
                Size = entry.Size,
                ModifiedAt = entry.ModifiedAt,
                Format = entry.Format ?? string.Empty,
                Sha256 = entry.Sha256 ?? string.Empty,
                Title = entry.Title ?? string.Empty,
                Authors = entry.Authors ?? string.Empty,
                ThumbnailFileName = string.IsNullOrWhiteSpace(entry.ThumbnailFileName)
                    ? null
                    : Path.GetFileName(entry.ThumbnailFileName.Trim()),
                HasEmbeddedCover = !entry.IsDictionary
                    && (entry.HasEmbeddedCover || !string.IsNullOrWhiteSpace(entry.CoverPath)),
                IsDictionary = entry.IsDictionary
            };
        }

        if (existing?.Entries is not null && enumeratedBooks is not null)
        {
            var enumeratedMap = new Dictionary<string, KindleBook>(StringComparer.OrdinalIgnoreCase);
            foreach (var book in enumeratedBooks)
            {
                if (book is null || string.IsNullOrWhiteSpace(book.RelativePath)) continue;
                var key = NormalizeKey(book.RelativePath, booksDirectory);
                if (key.Length > 0) enumeratedMap[key] = book;
            }

            foreach (var oldEntry in existing.Entries)
            {
                if (oldEntry is null || string.IsNullOrWhiteSpace(oldEntry.RelativePath)) continue;
                if (!oldEntry.IsDictionary && string.IsNullOrWhiteSpace(oldEntry.Sha256)) continue;
                var key = NormalizeKey(oldEntry.RelativePath, booksDirectory);
                if (key.Length == 0 || deduped.ContainsKey(key)) continue;
                if (!enumeratedMap.TryGetValue(key, out var presentBook)) continue;
                if (!oldEntry.Matches(presentBook.Size, presentBook.ModifiedAt)) continue;

                deduped[key] = new KindleDeviceIndexEntry
                {
                    RelativePath = key,
                    Size = oldEntry.Size,
                    ModifiedAt = oldEntry.ModifiedAt,
                    Format = oldEntry.Format ?? string.Empty,
                    Sha256 = oldEntry.Sha256 ?? string.Empty,
                    Title = oldEntry.Title ?? string.Empty,
                    Authors = oldEntry.Authors ?? string.Empty,
                    ThumbnailFileName = string.IsNullOrWhiteSpace(oldEntry.ThumbnailFileName)
                        ? null
                        : Path.GetFileName(oldEntry.ThumbnailFileName.Trim()),
                    HasEmbeddedCover = oldEntry.HasEmbeddedCover,
                    IsDictionary = oldEntry.IsDictionary
                };
            }
        }

        var sortedNew = deduped.Values
            .OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var hasValidExistingId = existing is not null
            && existing.Version == CurrentVersion
            && !string.IsNullOrWhiteSpace(existing.DeviceId);
        var deviceId = hasValidExistingId
            ? existing!.DeviceId.Trim()
            : Guid.NewGuid().ToString("N");

        var changed = !hasValidExistingId || !EntriesEqual(existing!.Entries, sortedNew, booksDirectory);
        var document = new KindleDeviceIndexDocument
        {
            Version = CurrentVersion,
            DeviceId = deviceId,
            UpdatedAt = changed ? DateTimeOffset.UtcNow : existing!.UpdatedAt,
            Entries = sortedNew
        };
        return (document, changed);
    }

    public static string Serialize(KindleDeviceIndexDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    public static void TryWriteMassStorage(string deviceRootPath, KindleDeviceIndexDocument document)
    {
        if (string.IsNullOrWhiteSpace(deviceRootPath) || document is null) return;
        string? temporary = null;
        try
        {
            var root = Path.GetFullPath(deviceRootPath);
            if (!Directory.Exists(root) || IsReparsePoint(root)) return;
            var target = Path.GetFullPath(Path.Combine(root, FileName));
            if (!IsDirectlyUnderRoot(target, root)) return;
            if (File.Exists(target) && IsReparsePoint(target)) return;

            temporary = Path.GetFullPath(Path.Combine(root, $"{FileName}.libzora-part"));
            if (!IsDirectlyUnderRoot(temporary, root)) return;
            if (File.Exists(temporary) && IsReparsePoint(temporary)) return;

            var json = Serialize(document);
            File.WriteAllText(temporary, json, new UTF8Encoding(false));
            File.Move(temporary, target, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Device index updates must never fail a completed scan.
        }
        finally
        {
            if (temporary is not null)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch { }
            }
        }
    }

    private static bool EntriesEqual(
        IReadOnlyList<KindleDeviceIndexEntry>? existingEntries,
        IReadOnlyList<KindleDeviceIndexEntry> nextEntries,
        string? booksDirectory)
    {
        if (existingEntries is null) return nextEntries.Count == 0;
        var existingByKey = new Dictionary<string, KindleDeviceIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in existingEntries)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.RelativePath)) continue;
            var key = NormalizeKey(item.RelativePath, booksDirectory);
            if (key.Length == 0) continue;
            existingByKey[key] = item;
        }
        if (existingByKey.Count != nextEntries.Count) return false;

        foreach (var next in nextEntries)
        {
            if (!existingByKey.TryGetValue(next.RelativePath, out var current)) return false;
            if (!EntryEquals(current, next, booksDirectory)) return false;
        }
        return true;
    }

    private static bool EntryEquals(KindleDeviceIndexEntry current, KindleDeviceIndexEntry next, string? booksDirectory) =>
        string.Equals(NormalizeKey(current.RelativePath, booksDirectory), next.RelativePath, StringComparison.OrdinalIgnoreCase)
        && current.Matches(next.Size, next.ModifiedAt)
        && string.Equals(current.Format ?? string.Empty, next.Format ?? string.Empty, StringComparison.OrdinalIgnoreCase)
        && string.Equals(current.Sha256 ?? string.Empty, next.Sha256 ?? string.Empty, StringComparison.OrdinalIgnoreCase)
        && string.Equals(current.Title ?? string.Empty, next.Title ?? string.Empty, StringComparison.Ordinal)
        && string.Equals(current.Authors ?? string.Empty, next.Authors ?? string.Empty, StringComparison.Ordinal)
        && string.Equals(current.ThumbnailFileName ?? string.Empty, next.ThumbnailFileName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
        && current.HasEmbeddedCover == next.HasEmbeddedCover
        && current.IsDictionary == next.IsDictionary;

    private static string NormalizeSlashes(string? path) =>
        (path ?? string.Empty).Replace('\\', '/').Trim().Trim('/');

    private static bool IsDirectlyUnderRoot(string path, string root)
    {
        var directory = Path.GetDirectoryName(path);
        return directory is not null && string.Equals(
            directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}
