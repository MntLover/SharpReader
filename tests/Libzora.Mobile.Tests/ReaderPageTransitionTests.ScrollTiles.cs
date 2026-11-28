using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Libzora.Core;
using SkiaSharp;
using Xunit;

namespace Libzora.Mobile.Tests;

public sealed partial class ReaderPageTransitionTests
{
    [Fact]
    public Task WarmScrollMovesCachedPixelsWithoutRepaintingText() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([300, 300, 28]);
        fixture.Host.SeekToPixelScroll(20);
        await Render();
        DrawHost(fixture.Host);
        var tiles = GetField<object>(fixture.Host, "_scrollTiles");
        var before = TileCounter(tiles, "PaintCount");
        var clock = Stopwatch.StartNew();
        for (var step = 0; step < 60; step++)
        {
            fixture.Host.ScrollByPixel(1);
            DrawHost(fixture.Host);
        }
        Assert.Equal(before, TileCounter(tiles, "PaintCount"));
        Assert.True(TileCounter(tiles, "HitCount") >= 60);
        Assert.Null(GetField<object?>(fixture.Host, "_bitmap"));
        var cachedMilliseconds = clock.Elapsed.TotalMilliseconds;
        fixture.Host.UseCachedScrollRendering = false;
        fixture.Host.SeekToPixelScroll(20);
        DrawHost(fixture.Host);
        clock.Restart();
        for (var step = 0; step < 60; step++)
        {
            fixture.Host.ScrollByPixel(1);
            DrawHost(fixture.Host);
        }
        var legacyMilliseconds = clock.Elapsed.TotalMilliseconds;
        output.WriteLine($"60-frame warm scroll: tile renderer {cachedMilliseconds:F2} ms, legacy raster renderer {legacyMilliseconds:F2} ms; 0 tile repaints.");
        Assert.True(cachedMilliseconds < legacyMilliseconds,
            $"Cached scrolling must beat repainting text on every frame ({cachedMilliseconds:F2} ms vs {legacyMilliseconds:F2} ms).");
    }, CancellationToken.None);

    [Fact]
    public Task CachedTilesMatchTheLegacyPainterAcrossTileSeams() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 40, 28]);
        foreach (var offset in new[] { 0d, 70d, 255d, 256d, 257d })
        {
            fixture.Host.SeekToPixelScroll(offset);
            fixture.Host.UseCachedScrollRendering = false;
            var legacy = CaptureHost(fixture.Host);
            fixture.Host.UseCachedScrollRendering = true;
            var cached = CaptureHost(fixture.Host);
            Assert.Equal(legacy, cached);
        }
    }, CancellationToken.None);

    [Fact]
    public Task ThemeAndHighlightChangesInvalidateWarmTilesAndSnapshotUsesCurrentPixels() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 40, 28]);
        DrawHost(fixture.Host);
        var tiles = GetField<object>(fixture.Host, "_scrollTiles");
        var before = TileCounter(tiles, "PaintCount");
        fixture.Host.SetSpeechHighlight(10, 20);
        DrawHost(fixture.Host);
        Assert.True(TileCounter(tiles, "PaintCount") > before);
        before = TileCounter(tiles, "PaintCount");
        fixture.Host.ClearSpeechHighlight();
        DrawHost(fixture.Host);
        Assert.True(TileCounter(tiles, "PaintCount") > before);
        before = TileCounter(tiles, "PaintCount");
        fixture.Host.SetAppearance(new ReaderAppearanceSettings { Theme = ReaderTheme.Ink });
        DrawHost(fixture.Host);
        Assert.True(TileCounter(tiles, "PaintCount") > before);
        var top = await fixture.Host.CaptureVisiblePageAsync(CancellationToken.None);
        fixture.Host.ScrollByPixel(100);
        var moved = await fixture.Host.CaptureVisiblePageAsync(CancellationToken.None);
        Assert.NotNull(top);
        Assert.NotNull(moved);
        Assert.False(top.SequenceEqual(moved));
    }, CancellationToken.None);

    [Fact]
    public Task LongChapterScrollKeepsTileMemoryBounded() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([300, 300, 28]);
        var maximum = fixture.Host.GetScrollState().ScrollHeight - fixture.Host.Bounds.Height;
        for (var position = 0d; position < maximum; position += 200)
        {
            fixture.Host.SeekToPixelScroll(position);
            DrawHost(fixture.Host);
            var cache = GetField<object>(fixture.Host, "_scrollTiles");
            var snapshot = cache.GetType().GetProperty("Snapshot", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cache)!;
            var bytes = (long)snapshot.GetType().GetField("Item2")!.GetValue(snapshot)!;
            Assert.InRange(bytes, 1, 32L * 1024 * 1024);
        }
    }, CancellationToken.None);

    private static long TileCounter(object cache, string name) =>
        (long)cache.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cache)!;

    private static void DrawHost(NativeReaderHost host)
    {
        var drawing = new DrawingGroup();
        using var context = drawing.Open();
        host.Render(context);
    }

    private static byte[] CaptureHost(NativeReaderHost host)
    {
        using var target = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(host.Bounds.Width),
            (int)Math.Ceiling(host.Bounds.Height)), new Vector(96, 96));
        target.Render(host);
        using var stream = new MemoryStream();
        target.Save(stream, PngBitmapEncoderOptions.Default);
        using var bitmap = SKBitmap.Decode(stream.ToArray());
        return bitmap.Bytes;
    }
}
