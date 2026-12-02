namespace Libzora;

/// <summary>
/// UI-thread-owned transparent page pixels. Only the current spread and its
/// immediate neighbours survive; the byte budget also applies on HiDPI displays.
/// Cached buffers own no native drawing resources or font faces.
/// </summary>
internal sealed class NativeReaderPagePixelCache(long maximumBytes = 32L * 1024 * 1024)
{
    private sealed record Entry(byte[] Pixels, long Used);
    private readonly Dictionary<int, Entry> _entries = [];
    private object? _scene;
    private int _current;
    private long _clock;
    private long _bytes;
    internal long PaintCount { get; private set; }
    internal long HitCount { get; private set; }
    internal (int Count, long Bytes) Snapshot => (_entries.Count, _bytes);

    internal void BeginDraw(object scene, int current, int step)
    {
        if (!Equals(_scene, scene))
        {
            Clear();
            _scene = scene;
        }
        _current = current;
        foreach (var index in _entries.Keys.ToArray())
            if (index != current && index != current - step && index != current + step)
                Remove(index);
    }

    internal bool Contains(int page) => _entries.ContainsKey(page);

    internal byte[]? Get(int page)
    {
        if (!_entries.TryGetValue(page, out var entry)) return null;
        _entries[page] = entry with { Used = ++_clock };
        ++HitCount;
        return entry.Pixels;
    }

    // A cache that cannot hold both the visible page and a neighbour only adds
    // copying overhead. Large windows fall back to the existing single bitmap.
    internal bool CanStore(long bytes) => bytes > 0 && bytes <= maximumBytes / 2;

    internal bool Store(int page, byte[] pixels)
    {
        if (!CanStore(pixels.LongLength)) return false;
        Remove(page);
        while (_bytes + pixels.LongLength > maximumBytes)
        {
            var candidates = _entries.Where(pair => pair.Key != _current).ToArray();
            if (candidates.Length == 0) return false;
            Remove(candidates.MinBy(pair => pair.Value.Used).Key);
        }
        _entries[page] = new(pixels, ++_clock);
        _bytes += pixels.LongLength;
        ++PaintCount;
        return true;
    }

    private void Remove(int page)
    {
        if (_entries.Remove(page, out var entry)) _bytes -= entry.Pixels.LongLength;
    }

    internal void Clear()
    {
        _entries.Clear();
        _bytes = 0;
        _scene = null;
    }
}
