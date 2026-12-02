using System.Collections;
using System.Collections.Concurrent;
using Avalonia.Threading;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Layout;
using Xunit;

namespace Libzora.Mobile.Tests;

public sealed partial class ReaderPageTransitionTests
{
    [Fact]
    public Task PaginatedBoundaryTurnsReuseNeighborsAndTheOutgoingLastPage() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        var outgoing = GetField<ChapterLayout>(fixture.Host, "_layout");
        var incoming = CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]);
        fixture.Host.SeekToBoundary(true);
        await fixture.Reader.TurnAsync(1);
        Assert.Equal(fixture.Chapters[1], fixture.Host.LoadedChapterPath);
        Assert.Same(incoming, GetField<ChapterLayout>(fixture.Host, "_layout"));
        Assert.Equal(0, fixture.Host.CurrentPage);
        await fixture.Reader.TurnAsync(-1);
        Assert.Same(outgoing, GetField<ChapterLayout>(fixture.Host, "_layout"));
        Assert.Equal(outgoing.Pages.Count - 1, fixture.Host.CurrentPage);
        Assert.Equal(fixture.Chapters[0], fixture.Host.LoadedChapterPath);
        var saved = await fixture.Modules.Reader.Data.GetProgressAsync(fixture.FileId);
        Assert.NotNull(saved);
        Assert.Equal(0, saved.ChapterIndex);
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedNextPrefixIsReusedWithoutRequiringFullComposition() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 300, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        var prefix = CachedPaginatedLayout(fixture.Host, fixture.Chapters[1])!;
        Assert.False(prefix.IsComplete);
        await fixture.Navigate(1, partial: true);
        Assert.Same(prefix, GetField<ChapterLayout>(fixture.Host, "_layout"));
        await fixture.Reader.TurnAsync(1);
        Assert.Same(prefix, GetField<ChapterLayout>(fixture.Host, "_layout"));
        Assert.False(fixture.Host.IsLayoutComplete);
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedImmediateReverseDoesNotCompleteTheOutgoingLongChapter() => session.Session.Dispatch(async () =>
    {
        var completePasses = 0;
        await using var fixture = await ScrollFixture.Create([28, 300, 28], flow: 1, configureHost: host =>
        {
            host.PaginatedChapterPreloadEnabled = true;
            host.PaginatedComposeStarting = (path, complete, _) =>
            {
                if (complete && Path.GetFileName(path) == "chapter-1.xhtml") Interlocked.Increment(ref completePasses);
            };
        });
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        await fixture.Navigate(1, partial: true);
        var prefix = GetField<ChapterLayout>(fixture.Host, "_layout");
        Assert.False(prefix.IsComplete);
        await fixture.Reader.TurnAsync(-1);
        Assert.Equal(0, completePasses);
        Assert.Equal(fixture.Chapters[0], fixture.Host.LoadedChapterPath);
        Assert.Same(prefix, CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]));
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedColdBackwardTurnComposesFullChapterOnlyOnce() => session.Session.Dispatch(async () =>
    {
        var compositions = new ConcurrentQueue<bool>();
        await using var fixture = await ScrollFixture.Create([300, 28, 28], flow: 1, configureHost: host =>
        {
            host.PaginatedChapterPreloadEnabled = true;
            host.PaginatedPreloadMaximumWeight = 0;
            host.PaginatedComposeStarting = (path, complete, _) =>
            {
                if (Path.GetFileName(path) == "chapter-0.xhtml") compositions.Enqueue(complete);
            };
        });
        await fixture.Navigate(1);
        compositions.Clear();
        await fixture.Reader.TurnAsync(-1);
        Assert.Equal(new[] { true }, compositions.ToArray());
        Assert.True(fixture.Host.IsLayoutComplete);
        Assert.Equal(fixture.Host.PageCount - 1, fixture.Host.CurrentPage);
        Assert.Equal((0, 0L), fixture.Host.PaginatedPreloadSnapshot);
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedMatchingInflightPreparationIsAdoptedWithoutDuplicateComposition() => session.Session.Dispatch(async () =>
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var compositions = 0;
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1, configureHost: host =>
        {
            host.PaginatedChapterPreloadEnabled = true;
            host.PaginatedComposeStarting = (path, _, token) =>
            {
                if (Path.GetFileName(path) != "chapter-1.xhtml") return;
                Interlocked.Increment(ref compositions);
                started.TrySetResult();
                release.Wait(token);
            };
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var navigation = fixture.Navigate(1, partial: true);
            await Task.Yield();
            Assert.False(navigation.IsCompleted);
            release.Set();
            await navigation;
            Assert.Equal(1, compositions);
            Assert.Equal(fixture.Chapters[1], fixture.Host.LoadedChapterPath);
        }
        finally { release.Set(); }
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedUnrelatedBlockedWarmupCannotBlockForegroundOrPublishAfterStop() => session.Session.Dispatch(async () =>
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1, configureHost: host =>
        {
            host.PaginatedChapterPreloadEnabled = true;
            host.PaginatedComposeStarting = (path, _, _) =>
            {
                if (Path.GetFileName(path) != "chapter-1.xhtml") return;
                started.TrySetResult();
                // Deliberately ignore cancellation until released, simulating an
                // uninterruptible native shaping call. Foreground must not await it.
                release.Wait();
            };
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Navigate(2);
            Assert.Equal(fixture.Chapters[2], fixture.Host.LoadedChapterPath);
            fixture.Host.Stop();
            release.Set();
            try { await fixture.Host.PaginatedPreloadIdleTask; }
            catch (OperationCanceledException) { }
            await Render();
            Assert.Equal((0, 0L), fixture.Host.PaginatedPreloadSnapshot);
        }
        finally { release.Set(); }
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedPrefixWorkCannotSatisfyABackwardFullLayoutRequest() => session.Session.Dispatch(async () =>
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fullPasses = 0;
        await using var fixture = await ScrollFixture.Create([28, 300, 28], flow: 1, configureHost: host =>
        {
            host.PaginatedChapterPreloadEnabled = true;
            host.PaginatedComposeStarting = (path, complete, token) =>
            {
                if (Path.GetFileName(path) != "chapter-1.xhtml") return;
                if (complete) Interlocked.Increment(ref fullPasses);
                else { started.TrySetResult(); release.Wait(token); }
            };
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Navigate(1, partial: false);
            Assert.True(fixture.Host.IsLayoutComplete);
            Assert.Equal(1, fullPasses);
        }
        finally { release.Set(); }
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedCachedLayoutRejectsChangedSourceAndExpandedNotes() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        var cached = CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]);
        await File.AppendAllTextAsync(fixture.Chapters[1], "<!-- new prepared source version -->");
        await fixture.Navigate(1);
        Assert.NotSame(cached, GetField<ChapterLayout>(fixture.Host, "_layout"));
        var ordinary = GetField<ChapterLayout>(fixture.Host, "_layout");
        await fixture.Navigate(1, fragment: "note");
        Assert.True(fixture.Host.HasLoadedFootnoteFragment);
        Assert.NotSame(ordinary, GetField<ChapterLayout>(fixture.Host, "_layout"));
        Assert.Null(GetField<object?>(fixture.Host, "_installedPaginatedChapter"));
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedWindowIsTwoSidedAndByteBounded() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await fixture.Navigate(1);
        await WaitUntil(() => fixture.Host.PaginatedPreloadSnapshot.Entries == 2);
        Assert.NotNull(CachedPaginatedLayout(fixture.Host, fixture.Chapters[0]));
        Assert.NotNull(CachedPaginatedLayout(fixture.Host, fixture.Chapters[2]));
        Assert.Null(CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]));
        Assert.InRange(fixture.Host.PaginatedPreloadSnapshot.Weight, 1, fixture.Host.PaginatedPreloadMaximumWeight);
        fixture.Host.PaginatedPreloadMaximumWeight = 1;
        fixture.Host.PaginatedChapterPreloadEnabled = false;
        fixture.Host.PaginatedChapterPreloadEnabled = true;
        await Render();
        Assert.Equal((0, 0L), fixture.Host.PaginatedPreloadSnapshot);
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedSettingsChangeDiscardsOldNeighborsAndKeepsTheTextPosition() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        var old = CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]);
        var settings = new ReaderLayoutSettings { FlowMode = 1, FontScale = 1.7 };
        var position = fixture.Host.CurrentTextOffset;
        await fixture.Host.Configure(settings, 0, null, false, false);
        Assert.Equal(position, fixture.Host.CurrentTextOffset);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is { } cached
            && !ReferenceEquals(cached, old));
        Assert.NotSame(old, CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]));
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedMobileNeighborsSkipAuxiliaryChapters() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        var document = GetField<EpubReaderDocument>(fixture.Reader, "_epubDocument") with { AuxiliaryChapters = [fixture.Chapters[1]] };
        SetField(fixture.Reader, "_epubDocument", document);
        SetField(fixture.Reader, "_auxiliaryChapterPaths", new HashSet<string>([fixture.Chapters[1]], StringComparer.Ordinal));
        fixture.Reader.UseNativeFrontend();
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[2]) is not null);
        Assert.Null(CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]));
        fixture.Host.SeekToBoundary(true);
        await fixture.Reader.TurnAsync(1);
        Assert.Equal(fixture.Chapters[2], fixture.Host.LoadedChapterPath);
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedViewportChangeCannotReuseAnOldWidth() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        var old = CachedPaginatedLayout(fixture.Host, fixture.Chapters[1])!;
        fixture.Window.Width = 420;
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is { } current
            && current.Options.ViewportWidth != old.Options.ViewportWidth);
        Assert.NotSame(old, CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]));
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedTargetNavigationAnchorsArePartOfTheCacheIdentity() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]) is not null);
        var old = CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]);
        await fixture.Navigate(1, navigationFragments: ["note"]);
        var current = GetField<ChapterLayout>(fixture.Host, "_layout");
        Assert.NotSame(old, current);
        Assert.Contains("note", current.Options.NavigationFragments!);
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedMissingNextNeighborDoesNotPreventPreviousPreparation() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        fixture.Host.SetPaginatedChapterNeighbors(fixture.Chapters[0], fixture.Chapters[2], [],
            Path.Combine(fixture.Root, "missing.xhtml"), []);
        await WaitUntil(() => CachedPaginatedLayout(fixture.Host, fixture.Chapters[2]) is not null);
        Assert.Equal(fixture.Chapters[0], fixture.Host.LoadedChapterPath);
        Assert.Null(CachedPaginatedLayout(fixture.Host, fixture.Chapters[1]));
    }, CancellationToken.None);

    [Fact]
    public Task PaginatedGeometryReflowCannotBlessChangedSourceAsTheOldText() => session.Session.Dispatch(async () =>
    {
        await using var fixture = await ScrollFixture.Create([28, 28, 28], flow: 1,
            configureHost: host => host.PaginatedChapterPreloadEnabled = true);
        await File.AppendAllTextAsync(fixture.Chapters[0], "<!-- changed current source -->");
        await fixture.Host.Configure(new ReaderLayoutSettings { FlowMode = 1, FontScale = 1.7 }, 0, null, false, false);
        Assert.Null(GetField<object?>(fixture.Host, "_installedPaginatedChapter"));
    }, CancellationToken.None);

    private static ChapterLayout? CachedPaginatedLayout(NativeReaderHost host, string path)
    {
        foreach (var entry in GetField<IList>(host, "_paginatedChapters"))
        {
            var identity = entry!.GetType().GetProperty("Identity")!.GetValue(entry)!;
            if ((string)identity.GetType().GetProperty("Path")!.GetValue(identity)! == path)
                return (ChapterLayout)entry.GetType().GetProperty("Layout")!.GetValue(entry)!;
        }
        return null;
    }
}
