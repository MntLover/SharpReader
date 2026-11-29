using Xunit;

namespace Libzora.Mobile.Tests;

public sealed class ReaderWarmupCatalogTests
{
    [Fact]
    public void CompletedBooksAreSkippedUntilContentOrResumeVersionChanges()
    {
        var plan = new MobileReaderWarmupCatalog();
        var book = Guid.NewGuid();
        plan.Update([(book, "content:chapter-0")]);
        var firstVersion = plan.Version(book);
        plan.Complete(book, firstVersion);
        Assert.Empty(plan.PendingBooks);
        plan.Update([(book, "content:chapter-1")]);
        Assert.Equal(new[] { book }, plan.PendingBooks);
        // A late old warmup cannot mark a newer resume target as ready.
        plan.Complete(book, firstVersion);
        Assert.Equal(new[] { book }, plan.PendingBooks);
        plan.Complete(book, plan.Version(book));
        Assert.Empty(plan.PendingBooks);
        plan.Clear();
        Assert.Equal(new[] { book }, plan.PendingBooks);
    }

    [Fact]
    public async Task CatalogRefillsTheBoundedWorkerUntilTheEntireLibraryIsPrepared()
    {
        var plan = new MobileReaderWarmupCatalog();
        var books = Enumerable.Range(0, 300).Select(_ => (Guid.NewGuid(), "version")).ToArray();
        plan.Update(books);
        var calls = 0;
        MobileReaderCacheWarmup? worker = null;
        await using var queue = new MobileReaderCacheWarmup((id, _) =>
        {
            Interlocked.Increment(ref calls);
            plan.Complete(id, plan.Version(id));
            worker!.Enqueue(plan.PendingBooks);
            return Task.CompletedTask;
        }, maximumPending: 8);
        worker = queue;
        queue.Enqueue(plan.PendingBooks);
        await queue.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(300, calls);
        Assert.Empty(plan.PendingBooks);
    }

    [Fact]
    public void OnlySixLikelyOpensWarmParsedChaptersAndDeletedBooksLeaveThePlan()
    {
        var plan = new MobileReaderWarmupCatalog();
        var books = Enumerable.Range(0, 10).Select(_ => (Id: Guid.NewGuid(), Version: "v1")).ToArray();
        plan.Update(books);
        Assert.All(books.Take(6), book => Assert.True(plan.ShouldWarmChapter(book.Id)));
        Assert.All(books.Skip(6), book => Assert.False(plan.ShouldWarmChapter(book.Id)));
        plan.Update(books.Skip(1));
        Assert.Null(plan.Version(books[0].Id));
        Assert.DoesNotContain(books[0].Id, plan.PendingBooks);
    }
}
