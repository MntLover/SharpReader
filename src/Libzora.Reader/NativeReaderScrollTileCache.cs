using Avalonia.Media.Imaging;

namespace Libzora;

/// <summary>UI-thread-owned, byte-bounded immutable raster tiles. Visible tiles are pinned for a draw.</summary>
internal sealed class NativeReaderScrollTileCache(long maximumBytes = 32L * 1024 * 1024) : IDisposable
{
    private sealed record Entry(WriteableBitmap Bitmap, long Bytes, long Used);
    private readonly Dictionary<int, Entry> _entries = [];
    private readonly List<WriteableBitmap> _retiring = [];
    private readonly HashSet<int> _visible = [];
    private object? _scene;
    private long _clock;
    private long _bytes;
    internal long PaintCount { get; private set; }
    internal long HitCount { get; private set; }
    internal (int Count, long Bytes) Snapshot => (_entries.Count, _bytes);

    internal void BeginDraw(object scene, int first, int last)
    {
        // Bitmaps retired on an earlier frame are no longer referenced by the
        // pending compositor draw operations and can be freed safely.
        foreach (var retiring in _retiring) retiring.Dispose();
        _retiring.Clear();
        if (!Equals(_scene, scene))
        {
            Clear();
            _scene = scene;
        }
        _visible.Clear();
        for (var index = first; index <= last; index++) _visible.Add(index);
    }

    internal WriteableBitmap? Get(int index)
    {
        if (!_entries.TryGetValue(index, out var entry)) return null;
        _entries[index] = entry with { Used = ++_clock };
        HitCount++;
        return entry.Bitmap;
    }

    internal bool CanStore(long bytes) => bytes > 0 && bytes <= maximumBytes
        && bytes + _entries.Where(pair => _visible.Contains(pair.Key)).Sum(pair => pair.Value.Bytes) <= maximumBytes;

    internal bool Store(int index, WriteableBitmap bitmap, long bytes)
    {
        if (!CanStore(bytes)) return false;
        while (_bytes + bytes > maximumBytes)
        {
            var candidates = _entries.Where(pair => !_visible.Contains(pair.Key)).ToArray();
            if (candidates.Length == 0) return false;
            Remove(candidates.MinBy(pair => pair.Value.Used).Key);
        }
        Remove(index);
        _entries[index] = new(bitmap, bytes, ++_clock);
        _bytes += bytes;
        PaintCount++;
        return true;
    }

    private void Remove(int index)
    {
        if (!_entries.Remove(index, out var entry)) return;
        _bytes -= entry.Bytes;
        _retiring.Add(entry.Bitmap);
    }

    internal void Clear()
    {
        // Keep the textures alive until the next BeginDraw: the compositor may
        // still be consuming the frame that referenced them.
        foreach (var entry in _entries.Values) _retiring.Add(entry.Bitmap);
        _entries.Clear();
        _visible.Clear();
        _bytes = 0;
        _scene = null;
    }

    public void Dispose()
    {
        Clear();
        foreach (var bitmap in _retiring) bitmap.Dispose();
        _retiring.Clear();
    }
}
