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
/// Chapter navigation core, fonts and layout options.
/// </summary>
public sealed partial class NativeReaderHost : Control, IReaderHost, IReaderPageSnapshotProvider, IReaderAppearanceHost, IReaderConfiguredHost, IReaderLocationHost, IReaderLayoutNavigationHost, IReaderPaginationHost, IReaderAnnotationHost, IReaderSpeechHost, IReaderSelectionHost, IReaderAnnotationBoundsHost, IReaderFootnoteVisualHost, IReaderPageCountHost, IReaderVisualTransitionHost
{
    private bool SettingsChanged(ReaderLayoutSettings settings) =>
        settings.FontScale != _settings.FontScale
        || Math.Abs(settings.LineHeight - _settings.LineHeight) > 0.001
        || Math.Abs(settings.MaxWidth - _settings.MaxWidth) > 0.001
        || settings.VerticalWriting != _settings.VerticalWriting
        || settings.ParagraphIndent != _settings.ParagraphIndent
        || Math.Abs(settings.ParagraphSpacing - _settings.ParagraphSpacing) > 0.001
        || settings.ParagraphSpacingMatchesLineHeight != _settings.ParagraphSpacingMatchesLineHeight
        || settings.OverridePublisherLineHeight != _settings.OverridePublisherLineHeight
        || settings.OverridePublisherParagraphSpacing != _settings.OverridePublisherParagraphSpacing
        || settings.NaturalLatinTypography != _settings.NaturalLatinTypography
        || settings.HyphenateEnglish != _settings.HyphenateEnglish
        || settings.AvoidWidowsAndOrphans != _settings.AvoidWidowsAndOrphans
        || settings.AlignLeft != _settings.AlignLeft
        || settings.CjkLatinSpacing != _settings.CjkLatinSpacing
        || !string.Equals(settings.FontFamily, _settings.FontFamily, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(settings.LatinFontFamily, _settings.LatinFontFamily, StringComparison.OrdinalIgnoreCase)
        || settings.FlowMode != _settings.FlowMode
        || settings.TwoPageMode != _settings.TwoPageMode
        || settings.MangaMode != _settings.MangaMode
        || settings.MangaAutoCrop != _settings.MangaAutoCrop
        || Math.Abs(settings.BodyPadding - _settings.BodyPadding) > 0.001
        || settings.BodyBottomPadding != _settings.BodyBottomPadding;

    private Task<bool> NavigateCore(string chapterPath, string? fragment, ViewportReadingAnchor? readingAnchor = null,
        bool anchorPageStart = false, int? composeTextOffset = null, bool allowPartialCompose = false)
    {
        CancelPendingPageClick();
        var initialPage = _pageIndex;
        var initialScroll = _scrollOffset;
        var outgoingPaginated = ReferenceEquals(_installedPaginatedChapter?.Layout, _layout)
            ? _installedPaginatedChapter : null;
        _navigationTarget = null;
        _composePending = true;
        _relayoutTimer?.Stop();
        _viewportReadingAnchor = null;
        _viewportReadingState = null;
        _preserveViewportPosition = false;
        _relayoutCts?.Cancel();
        _navigationCts?.Cancel();
        _navigationCts?.Dispose();
        var navigationCts = new CancellationTokenSource();
        _navigationCts = navigationCts;
        var navigationToken = navigationCts.Token;
        var version = Interlocked.Increment(ref _navigationVersion);
        var navigationSource = Source;

        _pendingFragment = readingAnchor is not null || string.IsNullOrWhiteSpace(fragment) ? null : NormalizeFragment(fragment);
        _pendingRestoreOffset = null;
        _pendingRestorePage = null;
        _pendingRestoreRatio = null;
        _pendingSeekToEnd = false;
        _pendingReadingAnchor = readingAnchor;
        StopSelectionAutoPageTurn();
        _selectionActiveOffset = _selectionStart = _selectionEnd = _selectionAnchor = -1;
        _hasLastPointerPosition = false;
        _searchHits = null;
        _speechHighlight = null;
        InvalidateSpeechTextSnapshot();
        var handoffDown = _handoffScrollDown;
        var handoffScrollOffset = _handoffScrollOffset;
        var handoffFromNextDelta = _handoffFromNextChapterDelta;
        _handoffScrollDown = false;
        _handoffScrollOffset = null;
        _handoffFromNextChapterDelta = null;
        if (handoffDown)
        {
            _activeHandoffDirection = 1;
        }
        else if (handoffFromNextDelta.HasValue)
        {
            _activeHandoffDirection = -1;
        }
        else
        {
            _activeHandoffDirection = 0;
            _activeHandoffScrollDelta = 0;
        }
        _pendingScrollOffset = null;

        // Compose off the UI thread; layout and shaping are pure CPU work on
        // engine-owned state, and the result is applied back on the UI thread.
        var settings = _settings;
        var (width, height) = ResolveComposeViewportSize();
        var outgoingChapter = CaptureContinuousChapter();
        var cachedChapter = handoffDown || handoffFromNextDelta.HasValue
            ? ResolveContinuousPreview(chapterPath, settings, width, height, handoffFromNextDelta.HasValue) : null;
        _previousChapterPreviewCts?.Cancel();
        _partialScrollOverflow = 0;
        var startingArgs = new ReaderNavigationStartingEventArgs(navigationSource);
        NavigationStarting?.Invoke(this, startingArgs);
        if (startingArgs.Cancel)
        {
            navigationCts.Cancel();
            _composePending = false;
            NavigationCompleted?.Invoke(this, new ReaderNavigationCompletedEventArgs(navigationSource, false));
            return _navigationTask = Task.FromResult(false);
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _navigationTask = completion.Task;
        var navigationFragments = SnapshotNavigationFragments();
        var paginatedIdentity = CanPreloadPaginatedChapter && string.IsNullOrWhiteSpace(fragment) && !anchorPageStart
            ? GetPaginatedIdentity(chapterPath, settings, width, height, _showVerticalDebugBoxes, navigationFragments) : null;
        var (paginatedChapter, paginatedWork) = TakePaginatedChapter(paginatedIdentity,
            allowPartialCompose, composeTextOffset, readingAnchor);
        var companionChapterPath = _spreadCompanionChapterPath;
        var scrollNextChapterPath = _scrollNextChapterPath;
        var isSpread = IsSpread;
        _ = Dispatcher.UIThread.InvokeAsync(async () =>
        {
            TypesetEngine? navigationEngine = null;
            IDisposable? fontUse = null;
            using var adoptedCancellation = navigationToken.Register(() => paginatedWork?.Cancellation.Cancel());
            try
            {
                if (paginatedWork is not null)
                    paginatedChapter = await AdoptPaginatedChapterAsync(paginatedWork, paginatedIdentity,
                        allowPartialCompose, composeTextOffset, readingAnchor, navigationToken);
                var composed = await Task.Run(() =>
                {
                    navigationToken.ThrowIfCancellationRequested();
                    var content = paginatedChapter?.Content ?? cachedChapter?.Content ?? NativeReaderChapterContentCache.Shared.Load(
                        chapterPath, settings.ParagraphIndent,
                        string.IsNullOrWhiteSpace(fragment) ? null : NormalizeFragment(fragment), navigationToken);
                    var options = BuildOptions(settings, width, height, _showVerticalDebugBoxes, navigationFragments);
                    var fonts = FontLibrary;
                    fontUse = fonts.BeginComposition();
                    navigationEngine = new TypesetEngine(fonts, ownsFonts: false);
                    SelectReaderMainFont(navigationEngine, settings.FontFamily);
                    SelectReaderLatinFont(navigationEngine, settings.LatinFontFamily);
                    var stopAfter = allowPartialCompose
                        ? ResolveInitialComposeStop(content, fragment, readingAnchor, composeTextOffset)
                        : null;
                    if (paginatedChapter is null && cachedChapter is null)
                        PaginatedComposeStarting?.Invoke(chapterPath, !stopAfter.HasValue, navigationToken);
                    var layout = paginatedChapter?.Layout ?? cachedChapter?.Layout ?? navigationEngine.Compose(content, options, navigationToken,
                        anchorPageStart ? readingAnchor?.TextOffset : null, stopAfter);
                    var companionLayout = ComposeSpreadCompanion(
                        isSpread,
                        companionChapterPath,
                        options,
                        layout,
                        navigationEngine,
                        navigationToken);
                    var scrollNextLayout = outgoingChapter?.Matches(scrollNextChapterPath ?? "", settings, width, height) == true
                        ? outgoingChapter
                        : ComposeScrollNextChapter(scrollNextChapterPath, options, settings,
                            navigationEngine, navigationToken);
                    var paginatedWeight = paginatedIdentity is null ? 0
                        : paginatedChapter?.Weight ?? EstimatePaginatedWeight(content, layout);
                    return (content, options, layout, companionLayout, scrollNextLayout, paginatedWeight);
                }, navigationToken);

                navigationToken.ThrowIfCancellationRequested();
                if (_disposed || version != Volatile.Read(ref _navigationVersion))
                {
                    return;
                }

                if (readingAnchor is not null && _layout is { Pages.Count: > 0 }
                    && (_pageIndex != initialPage || Math.Abs(_scrollOffset - initialScroll) > 0.001))
                    _pendingReadingAnchor = CaptureViewportReadingAnchor();

                double? resolvedCarryDown = null;
                double? resolvedCarryUp = null;
                if (handoffDown && IsContinuousProseScroll)
                {
                    // Include every signed finger/inertia delta while loading,
                    // including direction reversals and motion beyond the runway.
                    resolvedCarryDown = (handoffScrollOffset ?? 0.0) + _activeHandoffScrollDelta;
                }
                else if (handoffFromNextDelta.HasValue && IsContinuousProseScroll)
                {
                    resolvedCarryUp = handoffFromNextDelta.Value - _activeHandoffScrollDelta;
                }
                if (CancelReversedContinuousHandoff(resolvedCarryDown, resolvedCarryUp))
                {
                    NavigationCompleted?.Invoke(this, new ReaderNavigationCompletedEventArgs(navigationSource, false));
                    completion.TrySetResult(false);
                    return;
                }
                _activeHandoffDirection = 0;
                _activeHandoffScrollDelta = 0;
                _activeHandoffScrollOrigin = 0;

                lock (_engineGate)
                {
                    var previous = _engine;
                    _engine = navigationEngine;
                    navigationEngine = null;
                    previous?.Dispose();
                }
                _content = composed.content;
                _loadedChapterSource = navigationSource;
                BuildTableTextRanges(composed.content);
                _loadedFootnoteFragment = string.IsNullOrWhiteSpace(fragment) ? null : NormalizeFragment(fragment);
                _options = composed.options;
                _layout = composed.layout;
                _spreadCompanionLayout = composed.companionLayout;
                _scrollNextChapterPreview = composed.scrollNextLayout;
                _scrollNextChapterLayout = composed.scrollNextLayout?.Layout;
                _scrollNextChapterLayoutPath = composed.scrollNextLayout?.Path;
                _scrollPreviousChapterPreview = handoffDown
                    && outgoingChapter?.Matches(_scrollPreviousChapterPath ?? "", settings, width, height) == true
                    ? outgoingChapter : null;
                _installedLayoutSettings = settings;
                _loadedPaginatedSource = paginatedIdentity;
                RememberInstalledPaginatedChapter(paginatedIdentity, composed.paginatedWeight);
                RetainInstalledLayoutFonts();
                InvalidateSpeechTextSnapshot();
                _loadedParagraphIndent = settings.ParagraphIndent;
                _composePending = false;
                MarkReaderPixelsDirty();
                _pageIndex = 0;
                if (resolvedCarryDown is { } carryDown)
                {
                    InstallContinuousScrollOffset(carryDown);
                }
                else if (resolvedCarryUp is { } carryUp && IsContinuousProseScroll)
                {
                    var targetOffset = ContinuousNextChapterStartY - carryUp;
                    InstallContinuousScrollOffset(targetOffset);
                }
                else if (readingAnchor is null)
                {
                    _scrollOffset = 0;
                }
                _lastPrefetchedSlice = -1;
                ResetMangaZoom();
                var (currentWidth, currentHeight) = ResolveComposeViewportSize();
                if (Math.Abs(width - currentWidth) > 0.01
                    || Math.Abs(height - currentHeight) > 0.01)
                {
                    var relayoutStopAfter = allowPartialCompose
                        ? ResolveInitialComposeStop(
                            composed.content,
                            fragment,
                            readingAnchor,
                            composeTextOffset)
                        : null;
                    await (RelayoutTask = RecomposeAsync(stopAfterTextOffset: relayoutStopAfter));
                }
                navigationToken.ThrowIfCancellationRequested();
                if (_disposed || version != Volatile.Read(ref _navigationVersion)) return;
                ApplyPendingPosition();
                PrefetchVisibleImages();
                InvalidateVisual();
                EmitScroll();
                NavigationCompleted?.Invoke(this, new ReaderNavigationCompletedEventArgs(navigationSource, true));
                completion.TrySetResult(true);
                CommitPaginatedNavigation(outgoingPaginated);
                PreloadPreviousContinuousChapter();
            }
            catch (OperationCanceledException) when (navigationToken.IsCancellationRequested)
            {
                // A superseded request must not complete a newer waiter for
                // the same URI or report a spurious chapter-load failure.
                if (!_disposed && version == Volatile.Read(ref _navigationVersion))
                    _composePending = false;
            }
            catch (Exception exception)
            {
                Console.WriteLine($"[Libzora] navigation failed {chapterPath}: {exception.Message}");
                if (!_disposed && version == Volatile.Read(ref _navigationVersion))
                {
                    _composePending = false;
                    NavigationCompleted?.Invoke(this, new ReaderNavigationCompletedEventArgs(navigationSource, false));
                }
            }
            finally
            {
                if (version == Volatile.Read(ref _navigationVersion))
                {
                    _activeHandoffDirection = 0;
                    _activeHandoffScrollDelta = 0;
                }
                navigationEngine?.Dispose();
                fontUse?.Dispose();
                adoptedCancellation.Dispose();
                if (paginatedWork is not null) await FinishAdoptedPaginatedWorkAsync(paginatedWork);
                completion.TrySetResult(false);
            }
        });
        return completion.Task;
    }

    private TypesetEngine Engine
    {
        get
        {
            lock (_engineGate)
            {
                if (_engine is null)
                {
                    _engine = new TypesetEngine(FontLibrary, ownsFonts: false);
                }

                return _engine;
            }
        }
    }

    internal TypesetFontLibrary FontLibrary
    {
        get
        {
            lock (_fontLibraryGate)
            {
                return _fontLibrary ??= CreateFontLibrary();
            }
        }
    }

    private static ChapterLayout? ComposeSpreadCompanion(
        bool isSpread,
        string? companionPath,
        TypesetLayoutOptions options,
        ChapterLayout primaryLayout,
        TypesetEngine engine,
        CancellationToken cancellationToken)
    {
        if (!isSpread
            || !options.MangaMode
            || primaryLayout.Pages.Count != 1
            || string.IsNullOrWhiteSpace(companionPath)
            || !File.Exists(companionPath))
        {
            return null;
        }

        var content = NativeReaderChapterContentCache.Shared.Load(companionPath, options.ParagraphIndent, null, cancellationToken);
        return engine.Compose(content, options, cancellationToken);
    }

    private static ContinuousChapterPreview? ComposeScrollNextChapter(
        string? nextChapterPath,
        TypesetLayoutOptions options,
        ReaderLayoutSettings settings,
        TypesetEngine engine,
        CancellationToken cancellationToken)
    {
        if (!options.ContinuousScroll
            || string.IsNullOrWhiteSpace(nextChapterPath)
            || !File.Exists(nextChapterPath))
        {
            return null;
        }

        try
        {
            var content = NativeReaderChapterContentCache.Shared.Load(nextChapterPath, options.ParagraphIndent, null, cancellationToken);
            return new ContinuousChapterPreview(nextChapterPath, content,
                engine.Compose(content, options, cancellationToken, stopAfterTextOffset: 6000), settings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private ChapterLayout Compose(
        ChapterContent content,
        TypesetLayoutOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_engineGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Engine.Compose(content, options, cancellationToken);
        }
    }

    internal static string GetBundledFontPath() => OperatingSystem.IsAndroid()
        ? "/system/fonts/NotoSerifCJK-Regular.ttc"
        : Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", BundledFontFileName);

    /// <summary>
    /// Faces bundled next to the reading font for glyphs the CJK face does not
    /// cover. iOS cannot read the system font directory, so these are the only
    /// fallbacks available on device.
    /// </summary>
    private static readonly string[] BundledFallbackFontFileNames =
    [
        "NotoEmoji.ttf",
        "NotoSansSymbols2-Regular.ttf",
    ];

    private static IEnumerable<string> GetBundledFallbackFontPaths()
    {
        var fontDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
        foreach (var fileName in BundledFallbackFontFileNames)
        {
            yield return Path.Combine(fontDirectory, fileName);
        }
    }

    private static IEnumerable<string> GetReaderFontCandidatesForFamily(string family)
    {
        var normalized = family.Trim();
        if (string.Equals(normalized, ReaderFontDefaults.DefaultFamily, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, ReaderFontDefaults.BundledFamily, StringComparison.OrdinalIgnoreCase))
        {
            yield return GetBundledFontPath();
            yield break;
        }

        var windowsFontDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var windowsFileNames = normalized switch
        {
            "Microsoft YaHei UI" => new[] { "msyh.ttc", "msyhl.ttc", "msyh.ttf" },
            "SimSun" => new[] { "simsun.ttc", "simsun.ttf" },
            "SimHei" => new[] { "simhei.ttf", "simhei.ttc" },
            "KaiTi" => new[] { "simkai.ttf", "simkai.ttc" },
            "DengXian" => new[] { "Deng.ttf", "Dengl.ttf", "Dengb.ttf" },
            _ => Array.Empty<string>(),
        };
        if (!string.IsNullOrWhiteSpace(windowsFontDirectory))
        {
            foreach (var fileName in windowsFileNames)
                yield return Path.Combine(windowsFontDirectory, fileName);
        }

        var platformPaths = normalized switch
        {
            "Source Han Serif SC" => new[]
            {
                "/usr/share/fonts/opentype/source-han-serif/SourceHanSerifSC-Regular.otf",
                "/usr/share/fonts/opentype/source-han-serif/SourceHanSerifCN-Regular.otf",
                "/usr/share/fonts/truetype/adobe-source-han-serif/SourceHanSerifSC-Regular.otf",
                "/System/Library/Fonts/SourceHanSerifSC-Regular.otf",
            },
            "Noto Serif CJK SC" => new[]
            {
                "/usr/share/fonts/opentype/noto/NotoSerifCJK-Regular.ttc",
                "/usr/share/fonts/truetype/noto/NotoSerifCJK-Regular.ttc",
                "/usr/share/fonts/opentype/noto/NotoSerifCJK-Regular.otf",
            },
            _ => Array.Empty<string>(),
        };
        foreach (var path in platformPaths)
            yield return path;
    }

    private static string? ResolveReaderFontPath(string? family)
    {
        if (string.IsNullOrWhiteSpace(family))
            return GetBundledFontPath();

        // Platform faces have no file path; SelectReaderMainFont asks the
        // font library to load them through the platform font manager.
        if (TypesetFontLibrary.IsSystemFontKey(family))
            return null;

        // Catalog and imported fonts live in the app container. Their
        // absolute paths are rebuilt at launch because iOS changes the
        // container path on reinstall and update.
        if (ReaderFontRegistry.TryResolve(family, out var userFontPath))
            return userFontPath;

        foreach (var part in family.Split(
                     ',',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var candidate in GetReaderFontCandidatesForFamily(part))
            {
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    private static readonly Lazy<IReadOnlyList<string>> CachedReaderFontCandidates =
        new(ProbeReaderFontCandidates);

    private static IReadOnlyList<string> GetReaderFontCandidates() => CachedReaderFontCandidates.Value;

    private static IReadOnlyList<string> ProbeReaderFontCandidates()
    {
        var paths = new List<string>(GetBundledFallbackFontPaths());
        var windowsFontDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrWhiteSpace(windowsFontDirectory))
        {
            paths.AddRange(new[]
            {
                "segoeui.ttf",
                "msyh.ttc",
                "msyhl.ttc",
                "msyh.ttf",
                "simsun.ttc",
                "simsun.ttf",
                "simhei.ttf",
                "simhei.ttc",
                "simkai.ttf",
                "simkai.ttc",
                "Deng.ttf",
                "Dengl.ttf",
                "Dengb.ttf",
                "seguiemj.ttf",
                "seguisym.ttf",
                "malgun.ttf",
            }.Select(fileName => Path.Combine(windowsFontDirectory, fileName)));
        }

        paths.AddRange(new[]
        {
            // Android
            "/system/fonts/NotoSansCJK-Regular.ttc",
            "/system/fonts/Roboto-Regular.ttf",
            "/system/fonts/NotoColorEmoji.ttf",
            "/system/fonts/NotoSansSymbols-Regular.ttf",
            "/system/fonts/NotoSansSymbols2-Regular.ttf",
            // Linux
            "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/truetype/noto/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
            "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf",
            "/usr/share/fonts/truetype/noto/NotoSansSymbols2-Regular.ttf",
            "/usr/share/fonts/opentype/noto/NotoSerifCJK-Regular.ttc",
            "/usr/share/fonts/truetype/noto/NotoSerifCJK-Regular.otf",
            "/usr/share/fonts/opentype/source-han-serif/SourceHanSerifSC-Regular.otf",
            "/usr/share/fonts/opentype/source-han-serif/SourceHanSerifCN-Regular.otf",
            "/usr/share/fonts/truetype/adobe-source-han-serif/SourceHanSerifSC-Regular.otf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            // macOS. Apple Color Emoji is intentionally not listed: the face is
            // ~190 MB and the bundled Noto Emoji covers the same characters.
            "/System/Library/Fonts/PingFang.ttc",
            "/System/Library/Fonts/Hiragino Sans GB.ttc",
            "/System/Library/Fonts/Apple Symbols.ttf",
            "/System/Library/Fonts/AppleSDGothicNeo.ttc",
            "/System/Library/Fonts/SourceHanSerifSC-Regular.otf",
        });

        return paths
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static TypesetFontLibrary CreateFontLibrary()
    {
        var main = GetBundledFontPath();
        if (!File.Exists(main))
        {
            throw new InvalidOperationException($"Bundled reader font is missing: {main}");
        }

        var fonts = new List<string>();
        foreach (var candidate in GetReaderFontCandidates())
        {
            if (!string.Equals(candidate, main, StringComparison.OrdinalIgnoreCase)
                && !fonts.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                fonts.Add(candidate);
            }
        }

        return new TypesetFontLibrary(main, fonts);
    }

    private void SelectReaderMainFont(string? family)
    {
        lock (_engineGate)
        {
            SelectReaderMainFont(Engine, family);
        }
    }

    private static void SelectReaderMainFont(TypesetEngine engine, string? family)
    {
        if (!string.IsNullOrWhiteSpace(family)
            && string.Equals(
                family.Trim(),
                ReaderFontDefaults.SystemDefaultFamily,
                StringComparison.OrdinalIgnoreCase))
        {
            // "System default" is resolved per platform so the same synced
            // preference picks PingFang SC on Apple platforms, Microsoft
            // YaHei UI on Windows and Noto CJK on Linux.
            foreach (var defaultFamily in ReaderFontDefaults.GetSystemDefaultFamilies())
            {
                if (engine.Fonts.TryEnsureSystemFont(defaultFamily, out var defaultKey)
                    && engine.Fonts.TrySetMainFont(defaultKey))
                {
                    return;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(family) && TypesetFontLibrary.IsSystemFontKey(family))
        {
            var systemFamily = family[ReaderFontDefaults.SystemFamilyPrefix.Length..].Trim();
            if (engine.Fonts.TryEnsureSystemFont(systemFamily, out var systemKey)
                && engine.Fonts.TrySetMainFont(systemKey))
            {
                return;
            }
        }

        var selected = ResolveReaderFontPath(family) ?? GetBundledFontPath();
        // Imported/user fonts are not part of the fallback candidate list, so
        // register the chosen face before making it the main one.
        engine.Fonts.TryEnsureFont(selected);
        engine.Fonts.TrySetMainFont(selected);
    }

    private static void SelectReaderLatinFont(TypesetEngine engine, string? family)
    {
        if (string.IsNullOrWhiteSpace(family)
            || string.Equals(family.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            engine.Fonts.TrySetLatinFont(null);
            return;
        }

        if (TypesetFontLibrary.IsSystemFontKey(family))
        {
            var systemFamily = family[ReaderFontDefaults.SystemFamilyPrefix.Length..].Trim();
            if (engine.Fonts.TryEnsureSystemFont(systemFamily, out var systemKey)
                && engine.Fonts.TrySetLatinFont(systemKey))
            {
                return;
            }
        }

        var selected = ResolveReaderFontPath(family);
        if (selected is not null && engine.Fonts.TryEnsureFont(selected)
            && engine.Fonts.TrySetLatinFont(selected))
        {
            return;
        }

        engine.Fonts.TrySetLatinFont(null);
    }

    private static TypesetLayoutOptions BuildOptions(
        ReaderLayoutSettings settings,
        double width,
        double height,
        bool collectDebugBoxes = false,
        IReadOnlySet<string>? navigationFragments = null)
    {
        var mangaMode = settings.MangaMode;
        var vertical = !mangaMode && settings.VerticalWriting;
        var continuousScroll = !mangaMode && !vertical && settings.FlowMode == 0;
        var horizontalInset = mangaMode ? 0 : Math.Max(0, settings.BodyPadding);
        var verticalInset = (mangaMode || continuousScroll) ? 0 : settings.BodyPadding;
        if (!mangaMode && vertical)
        {
            (horizontalInset, verticalInset) = ReaderPlatformLayoutPolicy.GetVerticalPageInsets(
                width,
                height,
                settings.BodyPadding,
                settings.MaxWidth);
        }
        else if (!mangaMode)
        {
            // MaxWidth is the readable body width, not the bitmap width. Keep
            // it centered in the viewport while retaining the requested
            // padding on narrow windows.
            var available = Math.Max(1, width - horizontalInset * 2);
            var contentWidth = Math.Min(available, Math.Max(1, settings.MaxWidth));
            horizontalInset = Math.Max(horizontalInset, (width - contentWidth) / 2);
        }

        return new TypesetLayoutOptions
        {
            WritingMode = vertical ? TypesetWritingMode.VerticalRl : TypesetWritingMode.HorizontalTb,
            BaseFontSize = 16f * (float)settings.FontScale,
            LineHeight = (float)settings.LineHeight,
            ParagraphIndent = settings.ParagraphIndent,
            ParagraphSpacingEm = (float)settings.ParagraphSpacing,
            ParagraphSpacingMatchesLineHeight = settings.ParagraphSpacingMatchesLineHeight,
            OverridePublisherLineHeight = settings.OverridePublisherLineHeight,
            OverridePublisherParagraphSpacing = settings.OverridePublisherParagraphSpacing,
            NaturalLatinTypography = settings.NaturalLatinTypography,
            HyphenateEnglish = settings.HyphenateEnglish,
            AvoidWidowsAndOrphans = settings.AvoidWidowsAndOrphans,
            AlignLeft = settings.AlignLeft,
            CjkLatinSpacing = settings.CjkLatinSpacing,
            MangaMode = mangaMode,
            MangaAutoCrop = mangaMode && settings.MangaAutoCrop,
            SeamlessImageScroll = mangaMode && settings.FlowMode == 0,
            ContinuousScroll = continuousScroll,
            ViewportWidth = (float)width,
            ViewportHeight = (float)height,
            InsetHorizontal = (float)horizontalInset,
            InsetVertical = (float)verticalInset,
            InsetBottom = (mangaMode || continuousScroll) ? 0f : (float?)settings.BodyBottomPadding,
            CollectDebugBoxes = collectDebugBoxes,
            NavigationFragments = navigationFragments,
        };
    }

    /// <summary>
    /// Measures every EPUB chapter with the same loader, font library and
    /// viewport geometry as the visible native reader. The toolbar must not
    /// use the old plain-text estimate: images, footnotes, headings and
    /// vertical Latin runs all affect the real page count.
    /// </summary>
    public int[] EstimateChapterPageCounts(IReadOnlyList<string> chapterPaths,
        ReaderLayoutSettings settings, double width, double height,
        CancellationToken cancellationToken, (string ChapterPath, int PageCount)? knownChapter) =>
        EstimatePageCounts(chapterPaths, settings, width, height, cancellationToken, FontLibrary, knownChapter);

    internal static int[] EstimatePageCounts(
        IReadOnlyList<string> chapterPaths,
        ReaderLayoutSettings settings,
        double width,
        double height,
        CancellationToken cancellationToken,
        TypesetFontLibrary? sharedFonts = null,
        (string ChapterPath, int PageCount)? knownChapter = null)
    {
        var (cacheKey, cacheRoot, persistentKey) = BuildPageCountCacheKeys(
            chapterPaths, settings, width, height, knownChapter);
        lock (PageCountCacheLock)
        {
            if (PageCountCache.TryGetValue(cacheKey, out var cached))
            {
                cached.LastUse = ++_pageCountCacheTick;
                return cached.Counts.ToArray();
            }
        }

        if (cacheRoot is not null && persistentKey is not null
            && TryLoadPersistentPageCounts(cacheRoot, persistentKey, chapterPaths.Count) is { } persisted)
        {
            StoreInMemoryPageCountCache(cacheKey, persisted);
            return persisted;
        }

        var counts = EstimatePageCountsCore(
            chapterPaths, settings, width, height, cancellationToken, sharedFonts, knownChapter);
        cancellationToken.ThrowIfCancellationRequested();

        StoreInMemoryPageCountCache(cacheKey, counts);
        if (cacheRoot is not null && persistentKey is not null)
            SavePersistentPageCounts(cacheRoot, persistentKey, counts);
        return counts;
    }

    private static void StoreInMemoryPageCountCache(long cacheKey, int[] counts)
    {
        lock (PageCountCacheLock)
        {
            PageCountCache[cacheKey] = (counts.ToArray(), ++_pageCountCacheTick);
            while (PageCountCache.Count > 4)
            {
                long oldestUse = long.MaxValue;
                long? oldestKey = null;
                foreach (var entry in PageCountCache)
                {
                    if (entry.Value.LastUse >= oldestUse) continue;
                    oldestUse = entry.Value.LastUse;
                    oldestKey = entry.Key;
                }
                if (oldestKey is not { } key) break;
                PageCountCache.Remove(key);
            }
        }
    }
}
