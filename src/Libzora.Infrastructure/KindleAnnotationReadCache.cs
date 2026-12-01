using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Libzora.Core;

namespace Libzora.Infrastructure;

/// <summary>
/// Bounded in-memory cache for read-only Kindle clipping/annotation database parses.
/// Write-back snapshot and mutation paths always bypass this cache and read fresh bytes.
/// </summary>
internal sealed class KindleAnnotationReadCache
{
    private const int MaximumEntries = 8;

    private readonly object _gate = new();
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _lruOrder = new();

    public static string BuildFingerprint(
        string deviceIdentity,
        int maxItems,
        IEnumerable<(string Path, long Size, long ModifiedTicks)> databases,
        IEnumerable<string> sdrFolders)
    {
        var builder = new StringBuilder();
        builder.Append(deviceIdentity.Trim().ToUpperInvariant()).Append('|');
        builder.Append(maxItems.ToString(CultureInfo.InvariantCulture)).Append('|');
        foreach (var db in databases.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append(db.Path.Replace('\\', '/').TrimStart('/').ToUpperInvariant())
                .Append(':')
                .Append(db.Size.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(db.ModifiedTicks.ToString(CultureInfo.InvariantCulture))
                .Append(';');
        }
        builder.Append('|');
        foreach (var sdr in sdrFolders.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            builder.Append(sdr.Trim().ToUpperInvariant()).Append(';');

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    public bool TryGet(
        string deviceIdentity,
        string fingerprint,
        out IReadOnlyList<KindleClipping> clippings)
    {
        if (string.IsNullOrWhiteSpace(deviceIdentity) || string.IsNullOrWhiteSpace(fingerprint))
        {
            clippings = [];
            return false;
        }

        var key = MakeKey(deviceIdentity, fingerprint);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                _lruOrder.Remove(entry.Node);
                _lruOrder.AddLast(entry.Node);
                clippings = entry.Clippings;
                return true;
            }
        }

        clippings = [];
        return false;
    }

    public void Set(
        string deviceIdentity,
        string fingerprint,
        IReadOnlyList<KindleClipping> clippings)
    {
        if (string.IsNullOrWhiteSpace(deviceIdentity) || string.IsNullOrWhiteSpace(fingerprint)) return;
        ArgumentNullException.ThrowIfNull(clippings);

        var key = MakeKey(deviceIdentity, fingerprint);
        var snapshot = clippings.ToArray();
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                _lruOrder.Remove(existing.Node);
                _entries.Remove(key);
            }

            while (_entries.Count >= MaximumEntries && _lruOrder.First is { } oldest)
            {
                _lruOrder.RemoveFirst();
                _entries.Remove(oldest.Value);
            }

            var node = _lruOrder.AddLast(key);
            _entries[key] = new CacheEntry(deviceIdentity.Trim(), snapshot, node);
        }
    }

    public void InvalidateDevice(string? deviceIdentity)
    {
        if (string.IsNullOrWhiteSpace(deviceIdentity)) return;
        var target = deviceIdentity.Trim();
        lock (_gate)
        {
            var keysToRemove = _entries
                .Where(pair => pair.Value.DeviceIdentity.Equals(target, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Key)
                .ToArray();
            foreach (var key in keysToRemove)
            {
                if (_entries.Remove(key, out var removed))
                    _lruOrder.Remove(removed.Node);
            }
        }
    }

    private static string MakeKey(string deviceIdentity, string fingerprint) =>
        $"{deviceIdentity.Trim()}\n{fingerprint}";

    private sealed record CacheEntry(
        string DeviceIdentity,
        IReadOnlyList<KindleClipping> Clippings,
        LinkedListNode<string> Node);
}
