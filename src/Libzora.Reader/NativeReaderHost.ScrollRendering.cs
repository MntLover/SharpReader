using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Libzora.Core;
using Libzora.Layout;
using SkiaSharp;

namespace Libzora;

public sealed partial class NativeReaderHost
{
    /// <summary>Opt-in for the iOS native frontend. Other reader heads retain their existing painter.</summary>
    public bool UseCachedScrollRendering { get; set; }
    private NativeReaderScrollTileCache? _scrollTiles;
    private long _scrollPaintRevision;
    private ScrollScene? _scrollRenderScene;
    private DispatcherTimer? _scrollTilePrewarmTimer;
    private int _scrollPrewarmTileIndex = int.MinValue;
    private ScrollScene? _scrollPrewarmScene;
    private double _lastTileScrollOffset;
    private const int ScrollTileHeightDip = 128;
    private const long ScrollTileBudget = 32L * 1024 * 1024;

    private sealed record ScrollScene(ChapterLayout Layout, ChapterLayout? Previous, ChapterLayout? Next,
        double PreviousOrigin, double NextOrigin, double Width, double PageHeight, double Scale,
        TypesetPaintTheme Theme, long Revision);

    private void MarkReaderPixelsDirty()
    {
        _bitmapDirty = true;
        ++_scrollPaintRevision;
        ClearPaginatedPixels();
        _scrollTiles?.Clear();
        _scrollRenderScene = null;
    }

    private bool TryRenderCachedScroll(DrawingContext context)
    {
        try { return TryRenderCachedScrollCore(context); }
        catch
        {
            // Any platform-specific raster failure must degrade to the proven
            // full-page painter rather than terminate the reader. The cache is
            // detached, not disposed, because queued frames may still use it.
            _scrollTiles = null;
            _scrollPrewarmTileIndex = int.MinValue;
            return false;
        }
    }

    private bool TryRenderCachedScrollCore(DrawingContext context)
    {
        if (!UseCachedScrollRendering || !IsContinuousProseScroll || _layout is null || _options is null
            || _disposed || Bounds.Width < 1 || Bounds.Height < 1) return false;
        var scale = CurrentScaling;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(Bounds.Width * scale));
        var tilePixels = Math.Max(1, (int)Math.Floor(ScrollTileHeightDip * scale));
        var tileHeight = tilePixels / scale;
        var first = (int)Math.Floor(_scrollOffset / tileHeight);
        var last = (int)Math.Floor((_scrollOffset + Bounds.Height - 1 / scale) / tileHeight);
        var bytes = (long)pixelWidth * (tilePixels + 2) * 4;
        if (bytes * (last - first + 1) > ScrollTileBudget) return false;
        if (!double.IsFinite(_scrollOffset) || last - first > 8) return false;
        var scene = new ScrollScene(_layout,
            HasPreviousContinuousPreview ? _scrollPreviousChapterPreview?.Layout : null,
            HasNextContinuousPreview ? _scrollNextChapterLayout : null,
            ContinuousPreviousChapterStartY, ContinuousNextChapterStartY,
            Bounds.Width, ScrollPageHeight, scale, _paintTheme, _scrollPaintRevision);
        _scrollTiles ??= new NativeReaderScrollTileCache(ScrollTileBudget);
        _scrollTiles.BeginDraw(scene, first, last);
        _scrollRenderScene = scene;
        var visibleTiles = new List<(int Index, WriteableBitmap Bitmap)>(last - first + 1);
        for (var index = first; index <= last; index++)
        {
            var tile = _scrollTiles.Get(index) ?? CreateScrollTile(index, scene, pixelWidth, tilePixels);
            if (tile is null) return false;
            visibleTiles.Add((index, tile));
        }
        // The legacy whole-screen bitmap is retained until the compositor has
        // consumed any draw operation that still references it.
        if (_bitmap is { } retiredBitmap)
        {
            _bitmap = null;
            Dispatcher.UIThread.Post(retiredBitmap.Dispose, DispatcherPriority.ApplicationIdle);
        }
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            foreach (var (index, tile) in visibleTiles)
            {
                var top = index * tileHeight - _scrollOffset;
                // Each texture includes one physical pixel of bleed; clip its
                // valid band so fractional scrolling never exposes a seam.
                using (context.PushClip(new Rect(0, top, Bounds.Width, tileHeight)))
                    context.DrawImage(tile, new Rect(0, top - 1 / scale, Bounds.Width, tileHeight + 2 / scale));
            }
        }
        var direction = _scrollOffset >= _lastTileScrollOffset ? 1 : -1;
        _lastTileScrollOffset = _scrollOffset;
        QueueScrollTilePrewarm(direction > 0 ? last + 1 : first - 1, scene, pixelWidth, tilePixels);
        // One speculative neighbour is painted inside a render pass (never a
        // timer callback), and only after the scroll has been quiet for a
        // while. A failed speculative tile simply remains unpainted.
        if (_scrollPrewarmTileIndex != int.MinValue && Equals(_scrollPrewarmScene, scene)
            && _scrollTiles.Get(_scrollPrewarmTileIndex) is null && _scrollTiles.Snapshot.Count < 8)
            CreateScrollTile(_scrollPrewarmTileIndex, scene, pixelWidth, tilePixels);
        _scrollPrewarmTileIndex = int.MinValue;
        _scrollPrewarmScene = null;
        _bitmapDirty = false;
        NotifyPresentationFrameDrawn();
        return true;
    }

    private WriteableBitmap? CreateScrollTile(int index, ScrollScene scene, int pixelWidth, int tilePixels)
    {
        var bytes = (long)pixelWidth * (tilePixels + 2) * 4;
        if (_scrollTiles is null || !_scrollTiles.CanStore(bytes)) return null;
        var bitmap = new WriteableBitmap(new PixelSize(pixelWidth, tilePixels + 2),
            new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Premul);
        try
        {
            using (var frame = bitmap.Lock())
            using (var surface = SKSurface.Create(new SKImageInfo(pixelWidth, tilePixels + 2,
                       SKColorType.Bgra8888, SKAlphaType.Premul), frame.Address, frame.RowBytes))
            {
                if (surface is null) { bitmap.Dispose(); return null; }
                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.Scale((float)scene.Scale);
                var height = tilePixels / scene.Scale;
                PaintScrollContent(surface.Canvas, index * height - 1 / scene.Scale, height + 2 / scene.Scale);
                surface.Canvas.Flush();
            }
            if (_scrollTiles.Store(index, bitmap, bytes)) return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        bitmap.Dispose();
        return null;
    }

    /// <summary>
    /// Prewarming during a fast flick competes with the frames the finger is
    /// waiting for, so it starts only after a short quiet period.
    /// </summary>
    private void QueueScrollTilePrewarm(int index, ScrollScene scene, int pixelWidth, int tilePixels)
    {
        _scrollPrewarmTileIndex = int.MinValue;
        _scrollPrewarmScene = null;
        if (_scrollTilePrewarmTimer is null)
        {
            _scrollTilePrewarmTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(260)
            };
            _scrollTilePrewarmTimer.Tick += (_, _) =>
            {
                _scrollTilePrewarmTimer!.Stop();
                if (_disposed || !UseCachedScrollRendering || !IsContinuousProseScroll
                    || _scrollTiles is null || _scrollPrewarmTileIndex == int.MinValue) return;
                // Never allocate or paint from the timer: ask the next render
                // pass to include one speculative neighbour instead.
                InvalidateVisual();
            };
        }
        _scrollPrewarmTileIndex = index;
        _scrollPrewarmScene = scene;
        _scrollTilePrewarmTimer.Stop();
        _scrollTilePrewarmTimer.Start();
    }

    private byte[]? CaptureCachedScrollPage(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scale = CurrentScaling;
        var info = new SKImageInfo(Math.Max(1, (int)Math.Ceiling(Bounds.Width * scale)),
            Math.Max(1, (int)Math.Ceiling(Bounds.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var surface = SKSurface.Create(info);
        if (surface is null) return null;
        surface.Canvas.Clear(ReaderPalette.ToSkia(_palette.Page));
        surface.Canvas.Scale((float)scale);
        ReaderPaperTexture.Paint(surface.Canvas, new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height), _palette.Page, _appearance);
        // Captures are rare (entry/close), unlike scrolling. Compose the exact
        // current coordinates once without depending on a stale viewport bitmap.
        PaintScrollContent(surface.Canvas, _scrollOffset, Bounds.Height);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        token.ThrowIfCancellationRequested();
        return data?.ToArray();
    }
}
