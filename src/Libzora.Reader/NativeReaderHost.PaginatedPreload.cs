using Avalonia.Threading;
using Libzora.Core;
using Libzora.Layout;

namespace Libzora;

/// <summary>Opt-in, session-local two-sided pagination window. Never stores page pixels or progress.</summary>
public sealed partial class NativeReaderHost
{
    private const long PaginatedPreloadBudget = 16 * 1024 * 1024;
    private bool _paginatedPreloadEnabled;
    private long _paginatedPreloadGeneration;
    private int _paginatedRecompositions;
    private PaginatedNeighbors? _paginatedNeighbors;
    private PaginatedChapter? _installedPaginatedChapter;
    // Content source identity survives geometry invalidation, so recomposition
    // cannot accidentally bless old parsed text with a newly changed file's stamp.
    private PaginatedIdentity? _loadedPaginatedSource;
    private readonly List<PaginatedChapter> _paginatedChapters = [];
    private readonly HashSet<PaginatedWork> _paginatedWorkers = [];
    private PaginatedWork? _paginatedWork;
    // Only used by deterministic headless tests, never serialized or persisted.
    internal Action<string, bool, CancellationToken>? PaginatedComposeStarting { get; set; }
    internal long PaginatedPreloadMaximumWeight { get; set; } = PaginatedPreloadBudget;
    internal Task PaginatedPreloadIdleTask => Task.WhenAll(_paginatedWorkers.Select(work => work.Task));
    internal (int Entries, long Weight) PaginatedPreloadSnapshot =>
        (_paginatedChapters.Count, _paginatedChapters.Sum(entry => entry.Weight));

    /// <summary>iOS enables this explicitly; other hosts retain their existing navigation behavior.</summary>
    public bool PaginatedChapterPreloadEnabled
    {
        get => _paginatedPreloadEnabled;
        set
        {
            if (_paginatedPreloadEnabled == value || _disposed) return;
            _paginatedPreloadEnabled = value;
            InvalidatePaginatedPreload();
            SchedulePaginatedPreload();
        }
    }

    private bool CanPreloadPaginatedChapter => _paginatedPreloadEnabled && !_disposed
        && IsPaginated && !_settings.MangaMode;

    private sealed record PaginatedTarget(string Path, string[] Fragments, bool Complete);
    private sealed record PaginatedNeighbors(string Center, PaginatedTarget? Previous, PaginatedTarget? Next);
    private sealed record PaginatedIdentity(string Path, long Length, long Modified,
        ReaderLayoutSettings Settings, double Width, double Height, bool Debug, string Fragments, string Fonts)
    {
        public bool SourceMatches()
        {
            try
            {
                var file = new FileInfo(Path);
                return file.Exists && file.Length == Length && file.LastWriteTimeUtc.Ticks == Modified;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
    private sealed record PaginatedChapter(PaginatedIdentity Identity, ChapterContent Content, ChapterLayout Layout, long Weight);

    private sealed class PaginatedWork(PaginatedIdentity identity, bool complete, long generation,
        TypesetFontLibrary fonts) : IDisposable
    {
        public PaginatedIdentity Identity { get; } = identity;
        public bool Complete { get; } = complete;
        public long Generation { get; } = generation;
        public CancellationTokenSource Cancellation { get; } = new();
        public IDisposable FontUse { get; } = fonts.BeginComposition();
        public Task<PaginatedChapter?> Task { get; set; } = System.Threading.Tasks.Task.FromResult<PaginatedChapter?>(null);
        public bool Adopted { get; set; }
        public void Dispose()
        {
            FontUse.Dispose();
            Cancellation.Dispose();
        }
    }

    /// <summary>
    /// Supplies prepared ordinary reading destinations, each with its own TOC anchors.
    /// A pending destination window is not committed until navigation succeeds.
    /// Pass null for the center while progressive EPUB preparation is incomplete.
    /// </summary>
    public void SetPaginatedChapterNeighbors(string? chapterPath, string? previousPath,
        IEnumerable<string>? previousFragments, string? nextPath, IEnumerable<string>? nextFragments)
    {
        if (_disposed) return;
        var neighbors = chapterPath is null ? null : new PaginatedNeighbors(Path.GetFullPath(chapterPath),
            Target(previousPath, previousFragments, true), Target(nextPath, nextFragments, false));
        if (!SameWindow(_paginatedNeighbors, neighbors)) _paginatedAttemptedIdentities.Clear();
        _paginatedNeighbors = neighbors;
        if (neighbors is null)
        {
            InvalidatePaginatedPreload();
            return;
        }
        SchedulePaginatedPreload();

        static bool SameWindow(PaginatedNeighbors? left, PaginatedNeighbors? right) =>
            left?.Center == right?.Center && SameTarget(left?.Previous, right?.Previous) && SameTarget(left?.Next, right?.Next);
        static bool SameTarget(PaginatedTarget? left, PaginatedTarget? right) =>
            left?.Path == right?.Path && (left is null || right is not null && left.Fragments.SequenceEqual(right.Fragments));

        static PaginatedTarget? Target(string? path, IEnumerable<string>? fragments, bool complete) =>
            string.IsNullOrWhiteSpace(path) ? null : new(Path.GetFullPath(path), NormalizePreloadFragments(fragments), complete);
    }

    private static string[] NormalizePreloadFragments(IEnumerable<string>? fragments) =>
        (fragments ?? []).Where(fragment => !string.IsNullOrWhiteSpace(fragment))
            .Select(NormalizeFragment).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private PaginatedIdentity? GetPaginatedIdentity(string path, ReaderLayoutSettings settings,
        double width, double height, bool debug, IEnumerable<string>? fragments)
    {
        try
        {
            var file = new FileInfo(Path.GetFullPath(path));
            if (!file.Exists) return null;
            return new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, settings, width, height, debug,
                fragments is null ? "auto" : "explicit\0" + string.Join('\0', NormalizePreloadFragments(fragments)),
                FontIdentity(settings.FontFamily) + "\0" + FontIdentity(settings.LatinFontFamily));
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }

        static string FontIdentity(string? family)
        {
            var path = ResolveReaderFontPath(family);
            if (path is null) return family ?? "";
            var file = new FileInfo(path);
            return file.Exists ? $"{family}|{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}" : family ?? "";
        }
    }

    private void InvalidatePaginatedPreload()
    {
        ++_paginatedPreloadGeneration;
        foreach (var worker in _paginatedWorkers.ToArray()) worker.Cancellation.Cancel();
        _paginatedWork = null;
        _paginatedChapters.Clear();
        _paginatedAttemptedIdentities.Clear();
        _installedPaginatedChapter = null;
        if (!_disposed && _layout is not null && _fontLibrary is not null) RetainInstalledLayoutFonts();
    }

    private IEnumerable<PaginatedTarget> PaginatedTargets()
    {
        if (_paginatedNeighbors?.Next is { } next) yield return next;
        if (_paginatedNeighbors?.Previous is { } previous) yield return previous;
    }

    private void SchedulePaginatedPreload()
    {
        if (!CanPreloadPaginatedChapter || _composePending || _paginatedRecompositions > 0 || HasLoadedFootnoteFragment
            || _layout is not { IsComplete: true } || _options is null || _content is null
            || _paginatedNeighbors is null || _paginatedNeighbors.Center != _content.ChapterPath
            || _backgroundCompletionActive) return;
        var (width, height) = ResolveComposeViewportSize();
        if (_installedLayoutSettings != _settings || Math.Abs(width - _options.ViewportWidth) > 0.01
            || Math.Abs(height - _options.ViewportHeight) > 0.01) return;
        ReconcilePaginatedChapters();
        if (_paginatedWork is not null) return;
        var settings = _settings;
        foreach (var target in PaginatedTargets())
        {
            var identity = GetPaginatedIdentity(target.Path, settings, width, height, _showVerticalDebugBoxes, target.Fragments);
            if (identity is null || _paginatedAttemptedIdentities.Contains(identity) || _paginatedChapters.Any(entry => entry.Identity == identity
                && (!target.Complete || entry.Layout.IsComplete))) continue;
            // Do not speculatively compose an obviously oversized source. Exact retained
            // weight is checked after parsing and again after layout generation.
            if (identity.Length > PaginatedPreloadMaximumWeight / 4) continue;
            var fonts = FontLibrary; // Capture before dispatch; late workers cannot recreate disposed libraries.
            var work = new PaginatedWork(identity, target.Complete, _paginatedPreloadGeneration, fonts);
            _paginatedWork = work;
            _paginatedWorkers.Add(work);
            var options = BuildOptions(settings, width, height, _showVerticalDebugBoxes,
                new HashSet<string>(target.Fragments, StringComparer.Ordinal));
            var composeStarting = PaginatedComposeStarting;
            work.Task = Task.Run(() =>
            {
                var token = work.Cancellation.Token;
                token.ThrowIfCancellationRequested();
                var content = NativeReaderChapterContentCache.Shared.Load(target.Path, settings.ParagraphIndent, null, token);
                if (EstimatePaginatedWeight(content, null) > PaginatedPreloadMaximumWeight) return null;
                composeStarting?.Invoke(target.Path, target.Complete, token);
                token.ThrowIfCancellationRequested();
                using var engine = new TypesetEngine(fonts, ownsFonts: false);
                // The installed chapter has already selected these settings' faces.
                // A canceled old worker must never switch shared font choices back
                // after foreground navigation has selected a new family.
                var stop = target.Complete ? null : ResolveInitialComposeStop(content, null, null, null);
                var layout = engine.Compose(content, options, token, stopAfterTextOffset: stop);
                token.ThrowIfCancellationRequested();
                return new PaginatedChapter(identity, content, layout, EstimatePaginatedWeight(content, layout));
            }, work.Cancellation.Token);
            _ = PublishPaginatedWorkAsync(work);
            break;
        }
    }

    private async Task PublishPaginatedWorkAsync(PaginatedWork work)
    {
        PaginatedChapter? chapter = null;
        try { chapter = await work.Task; }
        catch (Exception exception) when (exception is not OutOfMemoryException) { /* Foreground retains its own fallback. */ }
        finally
        {
            // Publication must never own an adopted worker's lease/cancellation.
            if (!work.Adopted)
            {
                if (!_disposed && !work.Cancellation.IsCancellationRequested
                    && work.Generation == _paginatedPreloadGeneration && chapter?.Identity.SourceMatches() == true)
                {
                    var (width, height) = ResolveComposeViewportSize();
                    var target = PaginatedTargets().FirstOrDefault(target => target.Path == chapter.Identity.Path);
                    if (target is not null && (!target.Complete || chapter.Layout.IsComplete)
                        && chapter.Identity == GetPaginatedIdentity(target.Path, _settings,
                        width, height, _showVerticalDebugBoxes, target.Fragments)) StorePaginatedChapter(chapter);
                }
                var wasCanceled = work.Cancellation.IsCancellationRequested;
                FinishPaginatedWork(work);
                // A failed/oversized neighbor must not restart forever or starve the
                // other side. A window change or a subsequent navigation may retry.
                if (!_disposed && work.Generation == _paginatedPreloadGeneration)
                {
                    var (width, height) = ResolveComposeViewportSize();
                    if (!wasCanceled && PaginatedTargets().Any(target => work.Identity == GetPaginatedIdentity(target.Path,
                        _settings, width, height, _showVerticalDebugBoxes, target.Fragments)))
                        _paginatedAttemptedIdentities.Add(work.Identity);
                    SchedulePaginatedPreload();
                }
            }
        }
    }

    // Failed/oversized attempts are metadata only, bounded to the active window.
    private readonly HashSet<PaginatedIdentity> _paginatedAttemptedIdentities = [];

    private void FinishPaginatedWork(PaginatedWork work)
    {
        if (ReferenceEquals(_paginatedWork, work)) _paginatedWork = null;
        _paginatedWorkers.Remove(work);
        work.Dispose();
    }

    private void ReconcilePaginatedChapters()
    {
        var (width, height) = ResolveComposeViewportSize();
        var identities = PaginatedTargets().Select(target => GetPaginatedIdentity(target.Path, _settings,
            width, height, _showVerticalDebugBoxes, target.Fragments)).ToArray();
        _paginatedChapters.RemoveAll(entry => !identities.Contains(entry.Identity) || !entry.Identity.SourceMatches());
        if (_paginatedWork is { } work && (!identities.Contains(work.Identity)
            || PaginatedTargets().Any(target => target.Path == work.Identity.Path && target.Complete && !work.Complete)))
        {
            work.Cancellation.Cancel();
            _paginatedWork = null;
        }
        _paginatedAttemptedIdentities.RemoveWhere(identity => !identities.Contains(identity));
        if (_fontLibrary is not null && _layout is not null) RetainInstalledLayoutFonts();
    }

    private void StorePaginatedChapter(PaginatedChapter chapter)
    {
        if (chapter.Weight > PaginatedPreloadMaximumWeight) return;
        _paginatedChapters.RemoveAll(entry => entry.Identity.Path == chapter.Identity.Path);
        _paginatedChapters.Add(chapter);
        while (_paginatedChapters.Count > 2 || _paginatedChapters.Sum(entry => entry.Weight) > PaginatedPreloadMaximumWeight)
            _paginatedChapters.RemoveAt(0);
        if (_layout is not null) RetainInstalledLayoutFonts();
    }

    private static long EstimatePaginatedWeight(ChapterContent content, ChapterLayout? layout)
    {
        var weight = content.BodyText.Length * 4L + content.Blocks.Count * 128L
            + content.Blocks.Sum(block => block.Items.Count * 96L);
        if (layout is null) return weight;
        weight += layout.FragmentPages.Count * 128L;
        foreach (var page in layout.Pages)
        {
            weight += 256L + (page.Images.Count + page.Tables.Count + page.Decorations.Count
                + page.HotZones.Count + page.DebugBoxes.Count) * 256L;
            foreach (var run in page.Runs)
                weight += 192L + run.Glyphs.Length * 2L + (run.X.Length + run.Y.Length
                    + run.Clusters.Length + (run.InkShiftX?.Length ?? 0)) * 4L;
        }
        return weight;
    }

    private (PaginatedChapter? Chapter, PaginatedWork? Work) TakePaginatedChapter(PaginatedIdentity? identity,
        bool allowPartial, int? composeOffset, ViewportReadingAnchor? anchor)
    {
        if (!CanPreloadPaginatedChapter || identity is null)
        {
            _paginatedWork?.Cancellation.Cancel();
            _paginatedWork = null;
            return (null, null);
        }
        var cached = _paginatedChapters.FirstOrDefault(entry => entry.Identity == identity && entry.Identity.SourceMatches()
            && CoversPaginatedDestination(entry, allowPartial, composeOffset, anchor));
        if (cached is not null)
        {
            _paginatedWork?.Cancellation.Cancel();
            _paginatedWork = null;
            return (cached, null);
        }
        var work = _paginatedWork;
        if (work is not null && work.Identity == identity && (!allowPartial ? work.Complete : composeOffset is null && anchor is null)
            && !work.Cancellation.IsCancellationRequested)
        {
            work.Adopted = true;
            _paginatedWork = null;
            return (null, work);
        }
        _paginatedWork?.Cancellation.Cancel();
        _paginatedWork = null;
        return (null, null);
    }

    private async Task<PaginatedChapter?> AdoptPaginatedChapterAsync(PaginatedWork work, PaginatedIdentity? identity,
        bool allowPartial, int? composeOffset, ViewportReadingAnchor? anchor, CancellationToken navigationToken)
    {
        try
        {
            var prepared = await work.Task.WaitAsync(navigationToken);
            return prepared is not null && prepared.Identity == identity && prepared.Identity.SourceMatches()
                && CoversPaginatedDestination(prepared, allowPartial, composeOffset, anchor) ? prepared : null;
        }
        catch (Exception exception) when (!navigationToken.IsCancellationRequested && exception is not OutOfMemoryException)
        {
            // A canceled/failed speculative load cannot fail foreground navigation.
            return null;
        }
    }

    private async Task FinishAdoptedPaginatedWorkAsync(PaginatedWork work)
    {
        try { await work.Task; }
        catch (Exception exception) when (exception is not OutOfMemoryException) { }
        finally { FinishPaginatedWork(work); }
    }

    private static bool CoversPaginatedDestination(PaginatedChapter entry, bool allowPartial,
        int? composeOffset, ViewportReadingAnchor? anchor)
    {
        if (entry.Layout.IsComplete) return true;
        if (!allowPartial) return false;
        var stop = ResolveInitialComposeStop(entry.Content, null, anchor, composeOffset);
        return stop.HasValue && entry.Layout.Pages.Any(page => page.TextEndOffset >= stop.Value);
    }

    private void RememberInstalledPaginatedChapter(PaginatedIdentity? identity, long weight, bool ordinary = true)
    {
        _installedPaginatedChapter = CanPreloadPaginatedChapter && ordinary && identity is not null
            && _content is not null && _layout is not null && identity.SourceMatches()
            && weight <= PaginatedPreloadMaximumWeight
            ? new(identity, _content, _layout, weight) : null;
    }

    private void CommitPaginatedNavigation(PaginatedChapter? outgoing)
    {
        _paginatedAttemptedIdentities.Clear();
        if (!CanPreloadPaginatedChapter || _paginatedNeighbors?.Center != _content?.ChapterPath) return;
        ReconcilePaginatedChapters();
        if (outgoing is not null && outgoing.Identity.SourceMatches()
            && PaginatedTargets().Any(target => target.Path == outgoing.Identity.Path)) StorePaginatedChapter(outgoing);
        // Defer speculative composition until the current chapter's completion,
        // or the first paint for a fully composed chapter, has had priority.
        Dispatcher.UIThread.Post(SchedulePaginatedPreload, DispatcherPriority.Background);
    }
}
