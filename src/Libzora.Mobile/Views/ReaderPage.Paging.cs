using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Libzora.Core;

namespace Libzora.Mobile.Views;

/// <summary>Time-based scroll inertia and serialized page/chapter navigation.</summary>
public partial class ReaderPage
{
    private DispatcherTimer? _scrollInertiaTimer;
    private double _scrollInertiaVelocityY;
    private long _scrollInertiaLastTicks;
    private long _scrollInertiaLastFrameTicks;
    private long _scrollInertiaGeneration;

    private void StopScrollInertia(bool restartSpeech = false)
    {
        var wasMoving = _scrollInertiaVelocityY != 0;
        ++_scrollInertiaGeneration;
        _scrollInertiaTimer?.Stop();
        _scrollInertiaVelocityY = 0;
        _scrollInertiaLastTicks = 0;
        _scrollInertiaLastFrameTicks = 0;
        if (wasMoving)
        {
            RefreshNativeScrollPosition(notifyNative: true);
            if (restartSpeech && !_disposed && !_turning) ScheduleSpeechRestartAfterNavigation();
        }
        else FlushScrollPositionPresentation(notifyNative: true);
    }

    private void StartScrollInertia(NativeReaderHost host)
    {
        var now = Stopwatch.GetTimestamp();
        var age = _lastDragTicks > 0 ? (now - _lastDragTicks) / (double)Stopwatch.Frequency : 0;
        var velocity = MobileReaderScrollPhysics.ReleaseVelocity(_dragVelocityY, age, amplifyDrag: IsEpubScrollMode);
        if (velocity == 0)
        {
            FlushScrollPositionPresentation(notifyNative: true);
            return;
        }
        var generation = ++_scrollInertiaGeneration;
        _scrollInertiaVelocityY = velocity;
        _scrollInertiaLastTicks = now;
        _scrollInertiaLastFrameTicks = 0;
        var frameDriven = _usesNativeFrontend && IsEpubScrollMode;
        var topLevel = frameDriven ? TopLevel.GetTopLevel(host) : null;
        void OnFrame(TimeSpan _)
        {
            if (generation != _scrollInertiaGeneration || _disposed) return;
            _scrollInertiaLastFrameTicks = Stopwatch.GetTimestamp();
            AdvanceScrollInertia();
            if (generation == _scrollInertiaGeneration) topLevel?.RequestAnimationFrame(OnFrame);
        }
        // iOS text scrolling follows display commits instead of a competing
        // 125-Hz dispatcher loop. As in ReaderTransitionPlayer, a watchdog keeps
        // motion alive if a scene/headless host temporarily stops delivering RAF.
        _scrollInertiaTimer ??= new DispatcherTimer(DispatcherPriority.Render);
        _scrollInertiaTimer.Stop();
        _scrollInertiaTimer.Interval = TimeSpan.FromMilliseconds(frameDriven ? 16 : 8);
        _scrollInertiaTimer.Tick -= OnScrollInertiaTimer;
        _scrollInertiaTimer.Tick += OnScrollInertiaTimer;
        _scrollInertiaTimer.Start();
        topLevel?.RequestAnimationFrame(OnFrame);
    }

    private void OnScrollInertiaTimer(object? sender, EventArgs e)
    {
        if (_usesNativeFrontend && IsEpubScrollMode && _scrollInertiaLastFrameTicks > 0
            && (Stopwatch.GetTimestamp() - _scrollInertiaLastFrameTicks) / (double)Stopwatch.Frequency < 0.024)
            return;
        AdvanceScrollInertia();
    }

    private void AdvanceScrollInertia()
    {
        if (_disposed || IsChromeVisible || (_turning && !IsEpubScrollMode)
            || !IsContinuousVerticalScroll || IsMangaZoomed || _readerHost is not NativeReaderHost scrollHost)
        {
            StopScrollInertia();
            return;
        }
        var ticks = Stopwatch.GetTimestamp();
        var elapsed = (ticks - _scrollInertiaLastTicks) / (double)Stopwatch.Frequency;
        _scrollInertiaLastTicks = ticks;
        var step = MobileReaderScrollPhysics.Advance(_scrollInertiaVelocityY, elapsed, prose: IsEpubScrollMode);
        _scrollInertiaVelocityY = step.Velocity;
        scrollHost.ScrollByPixel(step.Distance);
        if (Math.Abs(_scrollInertiaVelocityY) < MobileReaderScrollPhysics.StopVelocity)
            StopScrollInertia(restartSpeech: true);
    }

    /// <summary>Turns one page, crossing into the neighboring chapter at its edge.</summary>
    public async Task TurnAsync(int direction)
    {
        HideSelectionBar();
        if (_turning) return;
        var turnId = ++_activeTurnId;
        _turning = true;
        var turnStarted = Stopwatch.GetTimestamp();
        CancellationTokenSource? transitionCts = null;
        Task? transitionTask = null;
        try
        {
            CancelInteractiveDragImmediate();
            await CancelAndAwaitActiveTransitionAsync();
            MarkNativeNavigation();
            _tts?.NotifyManualNavigation();
            // A page inside the prefix, or a backward handoff from its actual
            // first page, does not require the outgoing chapter's full layout.
            if (_readerHost is not NativeReaderHost cached || (!cached.CanTurn(direction)
                && !(direction < 0 && cached.PaginatedChapterPreloadEnabled && cached.IsPaginated
                    && !_layout.MangaMode && cached.CurrentPage == 0 && !cached.IsNavigationPending)))
                await EnsureLayoutCompleteAsync();
            if (_isPdf && (_pdfPage + direction < 1 || _pdfPage + direction > _pdfPageCount))
            {
                ShowEdgeNotice(direction);
                return;
            }
            if (!_isPdf && _readerHost is NativeReaderHost current && !current.CanTurn(direction))
            {
                var target = _epubDocument is null ? -1 : ResolveReadingChapter(_chapterIndex + direction, direction);
                if (_epubDocument is null || target < 0 || target >= _epubDocument.Chapters.Count)
                {
                    ShowEdgeNotice(direction);
                    return;
                }
            }
            PauseSpeechForManualNavigation();
            var surface = CreateTransitionSurface();
            var animation = IsPowerSavingActive ? ReaderTransitionPlayer.AnimationNone
                : ResolveTransitionAnimation(_shell.Preferences.Current.ReaderPageAnimation);
            var visualDirection = MobileReaderPagingPolicy.VisualDirection(
                direction, _layout.VerticalWriting, _isPdf, IsRightToLeftPaging);
            transitionCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            var transitionToken = transitionCts.Token;
            _transitionCts = transitionCts;
            var contentSwitched = false;
            transitionTask = ReaderTransitionPlayer.RunAsync(surface, animation, visualDirection, async () =>
            {
                ClearActiveSyncedMarker();
                if (_isPdf)
                {
                    await GoToPdfPageAsync(_pdfPage + direction, cancellationToken: transitionToken);
                    contentSwitched = true;
                    return true;
                }
                if (_readerHost is not NativeReaderHost host) return false;
                if (!host.TurnPage(direction))
                {
                    await GoToChapterAsync(host, _chapterIndex + direction, fromEnd: direction < 0, direction);
                    TraceChapterTurnStage("animation_ready", direction, turnStarted);
                }
                contentSwitched = true;
                return true;
            }, transitionToken, durationScale: MobileReaderPagingPolicy.PageAnimationDurationScale(
                _usesNativeFrontend, _shell.Preferences.Current.ReaderPageAnimation));
            _activeTransitionTask = transitionTask;
            // Unlock the next page turn once content has switched; settle its
            // remaining visual animation before the next navigation starts.
            while (!transitionTask.IsCompleted && !contentSwitched)
                await Task.WhenAny(transitionTask, Task.Delay(8, transitionToken));
            if (contentSwitched && turnId == _activeTurnId) _turning = false;
            await transitionTask;
            if (contentSwitched && !transitionToken.IsCancellationRequested)
                ScheduleSpeechRestartAfterNavigation();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { _shell.ShowToast(UiText.Localize(exception.Message)); }
        finally
        {
            if (transitionTask is not null && ReferenceEquals(_activeTransitionTask, transitionTask))
                _activeTransitionTask = null;
            if (ReferenceEquals(_transitionCts, transitionCts)) _transitionCts = null;
            transitionCts?.Dispose();
            if (turnId == _activeTurnId) _turning = false;
            ResumePendingSpeechRestartIfIdle();
        }
    }

    private async Task GoToChapterAsync(NativeReaderHost host, int chapter, bool fromEnd, int direction,
        double carryOffset = 0, double carryUpDelta = 0)
    {
        ClearActiveSyncedMarker();
        HideSelectionBar();
        if (_epubDocument is null) return;
        chapter = ResolveReadingChapter(chapter, direction < 0 ? -1 : 1);
        if (chapter < 0 || chapter >= _epubDocument.Chapters.Count)
        {
            StopScrollInertia();
            ShowEdgeNotice(direction);
            return;
        }
        var continuousHandoffDown = IsContinuousVerticalScroll && !fromEnd && direction > 0;
        var continuousHandoffUp = IsContinuousVerticalScroll && fromEnd && direction < 0 && carryUpDelta > 0;
        if (continuousHandoffDown)
            host.PrepareContinuousScrollHandoff(handoffDown: true, carryDownOffset: carryOffset);
        else if (continuousHandoffUp)
            host.PrepareContinuousScrollHandoff(carryUpDelta: carryUpDelta);
        var chapterStarted = Stopwatch.GetTimestamp();
        // The last page requires exact full pagination. Do not compose a prefix
        // first just to throw it away immediately on an opted-in cache miss.
        var paginatedFromEnd = host.PaginatedChapterPreloadEnabled && host.IsPaginated && !_layout.MangaMode && fromEnd;
        if (!await NavigateToChapterAsync(host, chapter, new Uri(_epubDocument.Chapters[chapter]),
                allowPartialCompose: !continuousHandoffUp && !paginatedFromEnd)) return;
        TraceChapterTurnStage("chapter_ready", direction, chapterStarted);
        if (fromEnd && !continuousHandoffUp)
        {
            await EnsureLayoutCompleteAsync();
            host.SeekToBoundary(toEnd: true);
        }
        TraceChapterTurnStage("target_positioned", direction, chapterStarted);
        UpdateEpubLabels();
        _ = SaveProgressSoonAsync(force: true);
    }

    [Conditional("DEBUG")]
    private static void TraceChapterTurnStage(string stage, int direction, long started)
    {
        if (Environment.GetEnvironmentVariable("LIBZORA_READER_PAGE_METRICS") != "1") return;
        Console.WriteLine($"[Libzora.PageTurn] stage={stage} direction={direction} elapsed_ms={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2}");
    }

    private void ShowEdgeNotice(int direction) =>
        _shell.ShowToast(direction < 0 ? UiText.Get("已经是第一页") : UiText.Get("已经是最后一页"));

    private async Task MoveChapterAsync(int direction)
    {
        _tts?.NotifyManualNavigation();
        PauseSpeechForManualNavigation();
        try
        {
            if (_isPdf) await GoToPdfPageAsync(_pdfPage + direction);
            else if (_readerHost is NativeReaderHost host)
                await GoToChapterAsync(host, _chapterIndex + direction, fromEnd: false, direction);
            ScheduleSpeechRestartAfterNavigation();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) { _shell.ShowToast(UiText.Localize(exception.Message)); }
        finally { ResumePendingSpeechRestartIfIdle(); }
    }
}
