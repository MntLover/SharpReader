using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Layout;
using SkiaSharp;

namespace Libzora;

/// <summary>
/// Relayout scheduling, recomposition and appearance.
/// </summary>
public sealed partial class NativeReaderHost : Control, IReaderHost, IReaderPageSnapshotProvider, IReaderAppearanceHost, IReaderConfiguredHost, IReaderLocationHost, IReaderLayoutNavigationHost, IReaderPaginationHost, IReaderAnnotationHost, IReaderSpeechHost, IReaderSelectionHost, IReaderAnnotationBoundsHost, IReaderFootnoteVisualHost, IReaderPageCountHost, IReaderVisualTransitionHost
{
    private void RetainInstalledLayoutFonts()
    {
        // Keep every face used by every page, not just the selected main face
        // or the visible page. Old system choices can become glyph fallbacks.
        // The worker's composition scope spans shaping through installation,
        // so deferred cleanup cannot unload its unpublished layout either.
        var fonts = FontLibrary;
        var retained = _layout!.Pages.SelectMany(page => page.Runs).Select(run => run.FontPath);
        if (_scrollNextChapterLayout is { Pages.Count: > 0 } nextLayout)
        {
            retained = retained.Concat(nextLayout.Pages.SelectMany(page => page.Runs).Select(run => run.FontPath));
        }
        if (_scrollPreviousChapterPreview is { } previousChapter)
        {
            retained = retained.Concat(previousChapter.Layout.Pages.SelectMany(page => page.Runs).Select(run => run.FontPath));
        }
        retained = retained.Concat(_paginatedChapters.SelectMany(entry => entry.Layout.Pages)
            .SelectMany(page => page.Runs).Select(run => run.FontPath));
        fonts.SetRetainedFontPaths(retained);
        fonts.ReleaseSystemFontsExcept(fonts.MainFontPath);
    }

    private async Task RecomposeAsync(
        ViewportReadingAnchor? readingAnchor = null,
        bool anchorPageStart = false,
        int? stopAfterTextOffset = null,
        bool isBackgroundCompletion = false)
    {
        if (_disposed || _content is null)
        {
            return;
        }

        _paginatedWork?.Cancellation.Cancel();
        _paginatedWork = null;
        var completingPartialLayout = _layout is { IsComplete: false };
        var viewportAnchor = readingAnchor ?? (_preserveViewportPosition && ViewportReadingPositionMatches()
            ? _viewportReadingAnchor : null);
        _preserveViewportPosition = false;
        var (width, height) = ResolveComposeViewportSize();
        var startOffset = _layout is not null
            && _pageIndex < _layout.Pages.Count
            ? _layout.Pages[_pageIndex].TextStartOffset
            : -1;

        var initialPage = _pageIndex;
        var initialScroll = _scrollOffset;
        var content = _content;
        var settings = _settings;
        var options = BuildOptions(settings, width, height, _showVerticalDebugBoxes, SnapshotNavigationFragments());
        var paginatedIdentity = CanPreloadPaginatedChapter && !HasLoadedFootnoteFragment
            && _loadedPaginatedSource?.SourceMatches() == true && !anchorPageStart
            ? GetPaginatedIdentity(content.ChapterPath, settings, width, height, _showVerticalDebugBoxes,
                options.NavigationFragments) : null;
        var companionPath = _spreadCompanionChapterPath;
        var scrollNextPath = _scrollNextChapterPath;
        var isSpread = IsSpread;
        _relayoutCts?.Cancel();
        using var request = new CancellationTokenSource();
        _relayoutCts = request;
        _backgroundCompletionActive = isBackgroundCompletion && completingPartialLayout;
        var token = request.Token;
        TypesetEngine? workerEngine = null;
        IDisposable? fontUse = null;
        ++_paginatedRecompositions;
        try
        {
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var fonts = FontLibrary;
                fontUse = fonts.BeginComposition();
                workerEngine = new TypesetEngine(fonts, ownsFonts: false);
                SelectReaderMainFont(workerEngine, settings.FontFamily);
                SelectReaderLatinFont(workerEngine, settings.LatinFontFamily);
                PaginatedComposeStarting?.Invoke(content.ChapterPath, !stopAfterTextOffset.HasValue, token);
                token.ThrowIfCancellationRequested();
                var layout = workerEngine.Compose(
                    content,
                    options,
                    token,
                    anchorPageStart ? viewportAnchor?.TextOffset : null,
                    stopAfterTextOffset);
                var companionLayout = ComposeSpreadCompanion(
                    isSpread,
                    companionPath,
                    options,
                    layout,
                    workerEngine,
                    token);
                var scrollNextLayout = ComposeScrollNextChapter(
                    scrollNextPath,
                    options,
                    settings,
                    workerEngine,
                    token);
                var paginatedWeight = paginatedIdentity is null ? 0 : EstimatePaginatedWeight(content, layout);
                return (layout, companionLayout, scrollNextLayout, paginatedWeight);
            }, token);
            if (_disposed || token.IsCancellationRequested || !ReferenceEquals(content, _content)) return;
            if (_layout is { Pages.Count: > 0 }
                && (_pageIndex != initialPage || Math.Abs(_scrollOffset - initialScroll) > 0.001))
                viewportAnchor = CaptureViewportReadingAnchor();
            lock (_engineGate)
            {
                var previous = _engine;
                _engine = workerEngine;
                workerEngine = null;
                _options = options;
                _layout = result.layout;
                _spreadCompanionLayout = result.companionLayout;
                _scrollNextChapterPreview = result.scrollNextLayout;
                _scrollNextChapterLayout = result.scrollNextLayout?.Layout;
                _scrollNextChapterLayoutPath = result.scrollNextLayout?.Path;
                _installedLayoutSettings = settings;
                if (_scrollPreviousChapterPreview is { } previousChapter
                    && !previousChapter.Matches(previousChapter.Path, settings, width, height))
                    _scrollPreviousChapterPreview = null;
                previous?.Dispose();
                RememberInstalledPaginatedChapter(paginatedIdentity, result.paginatedWeight);
                RetainInstalledLayoutFonts();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        finally
        {
            --_paginatedRecompositions;
            workerEngine?.Dispose();
            fontUse?.Dispose();
            if (ReferenceEquals(_relayoutCts, request))
            {
                _relayoutCts = null;
                _backgroundCompletionActive = false;
            }
        }
        InvalidateSpeechTextSnapshot();
        _composePending = false;

        if (IsScroll)
        {
            _scrollOffset = ClampScrollOffset(_scrollOffset);
        }
        else
        {
            if (IsSpread)
            {
                _pageIndex -= _pageIndex % 2;
            }

            if (startOffset >= 0)
            {
                var page = _layout.GetPageIndexOfOffset(startOffset);
                if (IsSpread && page > 0)
                {
                    page -= page % 2;
                }

                _pageIndex = page >= 0 ? page : 0;
            }
        }
        if (viewportAnchor is not null)
        {
            RestoreViewportReadingAnchor(viewportAnchor);
            _viewportReadingAnchor = viewportAnchor;
            RememberViewportReadingPosition();
        }
        else
        {
            _viewportReadingAnchor = null;
            _viewportReadingState = null;
        }
        if (completingPartialLayout && IsContinuousProseScroll && _partialScrollOverflow != 0)
        {
            var pendingDelta = _partialScrollOverflow;
            _partialScrollOverflow = 0;
            ScrollByPixel(pendingDelta);
        }
        PreloadPreviousContinuousChapter();
        Dispatcher.UIThread.Post(SchedulePaginatedPreload, DispatcherPriority.Background);
        PrefetchVisibleImages();

        if (!_disposed && _presentationFrameRequest is not null)
        {
            MarkReaderPixelsDirty();
            InvalidateVisual();
        }

        if (!_disposed && completingPartialLayout && _layout is { IsComplete: true })
        {
            LayoutCompleted?.Invoke(this, EventArgs.Empty);
            EmitScroll(layoutAdjusted: true);
        }
    }

    /// <summary>
    /// Starts the full layout pass for a chapter whose first screen was
    /// composed for immediate display. Idempotent while a completion is
    /// already running.
    /// </summary>
    public void CompleteLayoutInBackground()
    {
        if (_disposed || _composePending || _content is null || _layout is not { IsComplete: false }) return;
        if (_layoutCompletionScheduled && _layoutCompletionNavigationVersion == _navigationVersion
            && ReferenceEquals(_layoutCompletionContent, _content)
            && ReferenceEquals(RelayoutTask, _layoutCompletionTask)) return;
        _layoutCompletionScheduled = true;
        _layoutCompletionContent = _content;
        _layoutCompletionNavigationVersion = _navigationVersion;
        var sequence = ++_layoutCompletionSequence;
        _layoutCompletionTask = CompleteLayoutAfterPaintAsync(sequence, _content, _navigationVersion);
        RelayoutTask = _layoutCompletionTask;
    }

    /// <summary>
    /// Waits for the background completion before an operation that needs the
    /// whole chapter (page turn, seek, speech). Starts a fresh pass if the
    /// previous one was cancelled or installed another partial layout.
    /// </summary>
    public async Task EnsureCompleteLayoutAsync()
    {
        for (var attempt = 0; attempt < 4 && !_disposed && _layout is { IsComplete: false }; attempt++)
        {
            var running = RelayoutTask;
            if (!running.IsCompleted)
            {
                try { await running; }
                catch (OperationCanceledException) { }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    Console.WriteLine($"[Libzora] layout completion failed: {exception.Message}");
                    return;
                }
            }

            if (_disposed || _layout is not { IsComplete: false }) return;
            await (RelayoutTask = RecomposeAsync());
        }
    }

    private async Task CompleteLayoutAfterPaintAsync(long sequence, ChapterContent content, long navigationVersion)
    {
        try
        {
            await Task.Yield();
            if (_disposed || sequence != _layoutCompletionSequence || navigationVersion != _navigationVersion
                || !ReferenceEquals(content, _content)) return;
            await RecomposeAsync(isBackgroundCompletion: true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Console.WriteLine($"[Libzora] background layout completion failed: {exception.Message}");
        }
        finally
        {
            if (sequence == _layoutCompletionSequence)
            {
                _layoutCompletionScheduled = false;
                _layoutCompletionContent = null;
                _layoutCompletionTask = null;
            }
        }
    }

    /// <summary>Power-saving mode caps render scaling at 2x and uses pure OLED black for dark paper.</summary>
    public bool PowerSavingMode { get; private set; }

    public void SetPowerSavingMode(bool enabled)
    {
        if (PowerSavingMode == enabled) return;
        PowerSavingMode = enabled;
        _palette = ReaderPalette.For(_appearance.Theme, PowerSavingMode || _pureBlackBackground);
        _paintTheme = _palette.PaintTheme;
        MarkReaderPixelsDirty();
        InvalidateVisual();
    }

    public void SetPureBlackBackground(bool enabled)
    {
        if (_pureBlackBackground == enabled) return;
        _pureBlackBackground = enabled;
        _palette = ReaderPalette.For(_appearance.Theme, PowerSavingMode || _pureBlackBackground);
        _paintTheme = _palette.PaintTheme;
        MarkReaderPixelsDirty();
        InvalidateVisual();
    }

    /// <summary>Repaint only: selection, layout, page index and scroll offset stay intact.</summary>
    public void SetAppearance(ReaderAppearanceSettings appearance)
    {
        appearance = ReaderAppearanceSettings.Normalize(appearance);
        var palette = ReaderPalette.For(appearance.Theme, PowerSavingMode || _pureBlackBackground);
        if (_appearance == appearance && _palette == palette) return;
        _appearance = appearance;
        _palette = palette;
        _paintTheme = _palette.PaintTheme;
        ReaderAppearanceResources.PopulateControls(_scrollBar.Resources, appearance, PowerSavingMode || _pureBlackBackground);
        MarkReaderPixelsDirty();
        InvalidateVisual();
    }

    private double CurrentScaling
    {
        get
        {
            var raw = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            return PowerSavingMode ? Math.Min(2.0, raw) : raw;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (TryRenderCachedScroll(context)) return;
        var width = Math.Max(1, Bounds.Width);
        var height = Math.Max(1, Bounds.Height);
        var scaling = CurrentScaling;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(width * scaling));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(height * scaling));

        if (_bitmap is null
            || _bitmapPixelWidth != pixelWidth
            || _bitmapPixelHeight != pixelHeight)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(
                new PixelSize(pixelWidth, pixelHeight),
                new Vector(96, 96),
                PixelFormats.Bgra8888,
                AlphaFormat.Premul);
            _bitmapPixelWidth = pixelWidth;
            _bitmapPixelHeight = pixelHeight;
            MarkReaderPixelsDirty();
        }

        if (_bitmapDirty)
        {
            PaintCurrentPageBitmap(pixelWidth, pixelHeight, scaling);
            _bitmapDirty = false;
        }

        // ReaderRoot owns the paper surface. Keep this canvas transparent so
        // its texture continues seamlessly behind the native text and overlays.
        if (_bitmap is not null)
        {
            context.DrawImage(_bitmap, new Rect(0, 0, width, height));
            NotifyPresentationFrameDrawn();
            QueuePaginatedPixelPrewarm();
        }
    }
}
