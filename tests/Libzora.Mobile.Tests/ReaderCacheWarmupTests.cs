using Xunit;

namespace Libzora.Mobile.Tests;

public sealed class ReaderCacheWarmupTests
{
    [Fact]
    public async Task QueueIsBoundedDeduplicatedAndDoesNotBlockImport()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var queue = new MobileReaderCacheWarmup(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
        }, maximumPending: 2);
        await queue.PauseAsync();
        var book = Guid.NewGuid();
        queue.Enqueue([book, book, Guid.NewGuid(), Guid.NewGuid()]);
        Assert.Equal(2, queue.PendingCount);
        Assert.Equal(0, calls);
        queue.Resume();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, calls);
        queue.Enqueue([book]);
        Assert.Equal(1, queue.PendingCount);
        release.TrySetResult();
        await queue.WaitForIdleAsync();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ForegroundPauseCancelsAndDrainsBeforeReadingThenRetriesOnResume()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var active = 0;
        await using var queue = new MobileReaderCacheWarmup(async (_, token) =>
        {
            Assert.Equal(1, Interlocked.Increment(ref active));
            try
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                }
            }
            finally { Interlocked.Decrement(ref active); }
        });
        queue.Enqueue([Guid.NewGuid()]);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await queue.PauseAsync();
        Assert.Equal(0, active);
        Assert.Equal(1, queue.PendingCount);
        queue.Resume();
        await queue.WaitForIdleAsync();
        Assert.Equal(2, calls);
        Assert.Equal(0, active);
    }

    [Fact]
    public async Task AFailedBookDoesNotPreventLaterImportsFromBeingPrepared()
    {
        var calls = 0;
        await using var queue = new MobileReaderCacheWarmup((_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidDataException();
            return Task.CompletedTask;
        });
        queue.Enqueue([Guid.NewGuid(), Guid.NewGuid()]);
        await queue.WaitForIdleAsync();
        Assert.Equal(2, calls);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public async Task DisablingOrClearingCancelsAndDiscardsPendingWork()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var queue = new MobileReaderCacheWarmup(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        queue.Enqueue([Guid.NewGuid(), Guid.NewGuid()]);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await queue.SetEnabledAsync(false);
        Assert.Equal(0, queue.PendingCount);
        queue.Enqueue([Guid.NewGuid()]);
        Assert.Equal(0, queue.PendingCount);
        await queue.SetEnabledAsync(true);
        await queue.WaitForIdleAsync();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void OldPreferencesEnablePrewarmingAndTheSwitchCanDisableIt()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<MobilePreferences>("{}");
        Assert.NotNull(old);
        Assert.True(old.PrecacheOnImport);
        var changed = old with { PrecacheOnImport = false };
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<MobilePreferences>(
            System.Text.Json.JsonSerializer.Serialize(changed))!.PrecacheOnImport);
    }
}
