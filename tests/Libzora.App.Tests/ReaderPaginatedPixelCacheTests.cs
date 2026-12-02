using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Libzora.Core;
using Libzora.Layout;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace Libzora.Ui.Tests;

[Collection("Settings UI")]
[Trait("Category", "Slow")]
public sealed class ReaderPaginatedPixelCacheTests(SettingsUiSession session, ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task WarmTurnsReusePixelsWithoutRepagination(bool spread, bool vertical) => Run(async (scope, host) =>
    {
        host.UseCachedPaginatedRendering = true;
        Draw(host);
        Assert.True(host.TurnPage(1));
        Draw(host);
        var cache = Field<NativeReaderPagePixelCache>(host, "_pagePixels");
        var paints = cache.PaintCount;
        var layout = Field<ChapterLayout>(host, "_layout");
        var clock = Stopwatch.StartNew();
        for (var index = 0; index < 60; ++index)
        {
            Assert.True(host.TurnPage(index % 2 == 0 ? -1 : 1));
            Draw(host);
        }
        var cachedMs = clock.Elapsed.TotalMilliseconds;
        Assert.Equal(paints, cache.PaintCount);
        Assert.True(cache.HitCount >= 60);
        Assert.Same(layout, Field<ChapterLayout>(host, "_layout"));
        host.UseCachedPaginatedRendering = false;
        clock.Restart();
        for (var index = 0; index < 60; ++index)
        {
            Assert.True(host.TurnPage(index % 2 == 0 ? -1 : 1));
            Draw(host);
        }
        output.WriteLine($"60 warm turns (spread={spread}, vertical={vertical}): cached {cachedMs:F2} ms; original {clock.Elapsed.TotalMilliseconds:F2} ms; zero text repaints.");
    }, new(TwoPageMode: spread, VerticalWriting: vertical));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task CachedPagesMatchOriginalPixelsAndSnapshots(bool spread, bool vertical) => Run(async (scope, host) =>
    {
        for (var index = 0; index < 4; ++index)
        {
            host.UseCachedPaginatedRendering = false;
            var original = Capture(host);
            host.UseCachedPaginatedRendering = true;
            Assert.Equal(original, Capture(host));
            var page = host.CurrentPage;
            Assert.True(host.TurnPage(1));
            Capture(host);
            Assert.True(host.TurnPage(-1));
            // Snapshotting a dirty warm page must adopt its current cached pixels,
            // not photograph the bitmap left over from the next page.
            var warmSnapshot = await host.CaptureVisiblePageAsync(CancellationToken.None);
            host.UseCachedPaginatedRendering = false;
            var originalSnapshot = await host.CaptureVisiblePageAsync(CancellationToken.None);
            using var warm = SKBitmap.Decode(warmSnapshot);
            using var cold = SKBitmap.Decode(originalSnapshot);
            Assert.Equal(cold.Bytes, warm.Bytes);
            Assert.Equal(page, host.CurrentPage);
            Assert.Equal(original, Capture(host));
            Assert.True(host.TurnPage(1));
        }
    }, new(TwoPageMode: spread, VerticalWriting: vertical));

    [Fact]
    public Task VisualChangesInvalidatePagesIncludingWarmNeighbours() => Run(async (scope, host) =>
    {
        host.UseCachedPaginatedRendering = true;
        Draw(host);
        Assert.True(host.TurnPage(1));
        var oldPixels = Capture(host);
        Assert.True(host.TurnPage(-1));
        Draw(host);
        var cache = Field<NativeReaderPagePixelCache>(host, "_pagePixels");
        var layout = Field<ChapterLayout>(host, "_layout");
        var nextStart = layout.Pages[1].TextStartOffset;
        foreach (var change in new Action[]
        {
            () => host.SetSpeechHighlight(nextStart, 18),
            host.ClearSpeechHighlight,
            () => host.SetSearchHighlights([(nextStart + 5, 10)], null),
            () => host.SetSearchHighlights(null, null),
            () => host.SetAppearance(new ReaderAppearanceSettings { Theme = ReaderTheme.Ink }),
            () => host.SetAnnotations([new ReaderAnnotation { Id = Guid.NewGuid(), StartOffset = nextStart, EndOffset = nextStart + 10 }]),
            () => host.ClearSelection()
        })
        {
            change();
            Assert.Equal(0, cache.Snapshot.Count);
            host.SeekToBoundary(toEnd: false);
            Draw(host);
            Assert.True(host.TurnPage(1));
            var cached = Capture(host);
            host.UseCachedPaginatedRendering = false;
            Assert.Equal(cached, Capture(host));
            host.UseCachedPaginatedRendering = true;
            Assert.True(host.TurnPage(-1));
            Draw(host);
        }
        Assert.Same(layout, Field<ChapterLayout>(host, "_layout"));
        Assert.True(host.TurnPage(1));
        Assert.False(oldPixels.SequenceEqual(Capture(host)));
        await host.Configure(new ReaderLayoutSettings(FontScale: 1.8), 0, null, false, false);
        Assert.NotSame(layout, Field<ChapterLayout>(host, "_layout"));
        var changed = Capture(host);
        host.UseCachedPaginatedRendering = false;
        Assert.Equal(changed, Capture(host));
    });

    [Fact]
    public Task IdlePrewarmDoesNotChangeProgressAndNextTurnDoesNotPaint() => Run(async (scope, host) =>
    {
        host.UseCachedPaginatedRendering = true;
        Draw(host);
        var cache = Field<NativeReaderPagePixelCache>(host, "_pagePixels");
        var page = host.CurrentPage;
        var progress = host.CaptureContentPosition();
        var quote = host.GetCurrentPageQuote();
        var layout = Field<ChapterLayout>(host, "_layout");
        await Task.Delay(850);
        Assert.True(cache.Contains(page + 1));
        Assert.Equal(page, host.CurrentPage);
        Assert.Equal(progress, host.CaptureContentPosition());
        Assert.Equal(quote, host.GetCurrentPageQuote());
        Assert.Same(layout, Field<ChapterLayout>(host, "_layout"));
        var paints = cache.PaintCount;
        Assert.True(host.TurnPage(1));
        Draw(host);
        Assert.Equal(paints, cache.PaintCount);
        host.Stop();
        Assert.Equal((0, 0L), cache.Snapshot);
        await Task.Delay(700);
        Assert.Equal((0, 0L), cache.Snapshot);
    });

    [Fact]
    public Task ResizingAndChangingChaptersCannotReuseOldPagePixels() => Run(async (scope, host) =>
    {
        host.UseCachedPaginatedRendering = true;
        var before = Capture(host);
        var cache = Field<NativeReaderPagePixelCache>(host, "_pagePixels");
        var layout = Field<ChapterLayout>(host, "_layout");
        scope.Window.Width += 160;
        await ReaderTests.Render();
        await Task.Delay(150);
        await host.RelayoutTask;
        await ReaderTests.Render();
        Assert.NotSame(layout, Field<ChapterLayout>(host, "_layout"));
        var resized = Capture(host);
        host.UseCachedPaginatedRendering = false;
        Assert.Equal(resized, Capture(host));
        host.UseCachedPaginatedRendering = true;
        Draw(host);
        Assert.True(cache.Snapshot.Bytes > 0);
        var path = Path.Combine(scope.Paths.ReaderCache, "different-chapter.xhtml");
        await File.WriteAllTextAsync(path, "<html><body><h1>A completely different chapter</h1><p>New text, not the cached previous book page.</p></body></html>");
        Assert.True(await scope.Call<Task<bool>>("NavigateReaderHostAndWaitAsync", host, new Uri(path), CancellationToken.None, false));
        var changed = Capture(host);
        Assert.False(before.SequenceEqual(changed));
        host.UseCachedPaginatedRendering = false;
        Assert.Equal(changed, Capture(host));
    });

    [Fact]
    public Task LongChapterKeepsThreePageWindowAndDisablesItForScrollAndManga() => Run(async (scope, host) =>
    {
        host.UseCachedPaginatedRendering = true;
        Draw(host);
        var cache = Field<NativeReaderPagePixelCache>(host, "_pagePixels");
        do
        {
            Draw(host);
            Assert.InRange(cache.Snapshot.Count, 1, 3);
            Assert.InRange(cache.Snapshot.Bytes, 1, 32L * 1024 * 1024);
        } while (host.TurnPage(1));
        foreach (var settings in new[] { new ReaderLayoutSettings(FlowMode: 0), new ReaderLayoutSettings { MangaMode = true } })
        {
            await host.Configure(settings, 0, null, false, false);
            Draw(host);
            Assert.Equal((0, 0L), cache.Snapshot);
        }
    });

    private Task Run(Func<ReaderTestWindow, NativeReaderHost, Task> test, ReaderLayoutSettings? settings = null) =>
        session.Session.Dispatch(async () =>
        {
            await using var scope = await ReaderTestWindow.Create();
            using var host = await ReaderAppearanceTests.LoadChapter(scope, settings ?? new());
            try
            {
                await host.EnsureCompleteLayoutAsync();
                await ReaderTests.Render();
                await test(scope, host);
            }
            finally
            {
                scope.Set("_readerActiveHost", null);
                scope.Get<ContentControl>("ReaderActiveHostSlot").Content = null;
            }
            return true;
        }, CancellationToken.None);

    private static T Field<T>(NativeReaderHost host, string name) =>
        (T)typeof(NativeReaderHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    private static void Draw(NativeReaderHost host)
    {
        using var target = new RenderTargetBitmap(new PixelSize(1, 1), new Vector(96, 96));
        using var context = target.CreateDrawingContext();
        host.Render(context);
    }

    private static byte[] Capture(NativeReaderHost host)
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
