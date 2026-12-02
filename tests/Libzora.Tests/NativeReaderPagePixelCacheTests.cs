using Xunit;

namespace Libzora.Tests;

public sealed class NativeReaderPagePixelCacheTests
{
    [Fact]
    public void PageWindowDropsDistantPagesAndChangedScenes()
    {
        var cache = new NativeReaderPagePixelCache(100);
        var scene = new object();
        cache.BeginDraw(scene, 2, 1);
        Assert.True(cache.Store(1, new byte[20]));
        Assert.True(cache.Store(2, new byte[20]));
        Assert.True(cache.Store(3, new byte[20]));
        cache.BeginDraw(scene, 3, 1);
        Assert.False(cache.Contains(1));
        Assert.True(cache.Contains(2));
        Assert.True(cache.Contains(3));
        Assert.Equal((2, 40L), cache.Snapshot);
        cache.BeginDraw(new object(), 3, 1);
        Assert.Equal((0, 0L), cache.Snapshot);
    }

    [Fact]
    public void BudgetKeepsVisiblePageAndRejectsFramesWithoutRoomForANeighbour()
    {
        var cache = new NativeReaderPagePixelCache(100);
        cache.BeginDraw(new object(), 2, 1);
        Assert.True(cache.Store(2, new byte[45]));
        Assert.True(cache.Store(3, new byte[45]));
        Assert.True(cache.Store(1, new byte[45]));
        Assert.True(cache.Contains(2));
        Assert.False(cache.Contains(3));
        Assert.Equal((2, 90L), cache.Snapshot);
        Assert.False(cache.CanStore(51));
        Assert.False(cache.Store(3, new byte[51]));
        Assert.Equal((2, 90L), cache.Snapshot);
    }

    [Fact]
    public void SpreadWindowAndReplacementAccountingUseWholeViewports()
    {
        var cache = new NativeReaderPagePixelCache(100);
        var scene = new object();
        cache.BeginDraw(scene, 2, 2);
        foreach (var page in new[] { 0, 2, 4 }) Assert.True(cache.Store(page, new byte[20]));
        Assert.True(cache.Store(2, new byte[30]));
        Assert.Equal((3, 70L), cache.Snapshot);
        cache.BeginDraw(scene, 4, 2);
        Assert.False(cache.Contains(0));
        Assert.Equal((2, 50L), cache.Snapshot);
        cache.Clear();
        Assert.Equal((0, 0L), cache.Snapshot);
    }
}
