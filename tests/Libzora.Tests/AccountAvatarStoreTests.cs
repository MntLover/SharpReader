using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Tests;

public sealed class AccountAvatarStoreTests : IDisposable
{
    private readonly string _root = TestHelpers.CreateTempDirectory();
    private AppPaths Paths => new(_root);

    [Fact]
    public async Task MissingFileReturnsNullWithoutCreatingFiles()
    {
        var store = new AccountAvatarStore(Paths);
        var userId = Guid.NewGuid();

        var loaded = await store.LoadAvatarIdAsync(AccountRegion.International, userId);

        Assert.Null(loaded);
        Assert.False(File.Exists(store.GetSettingsPath(AccountRegion.International)));
        Assert.False(Directory.Exists(Path.Combine(Paths.Root, "regions", "international")));
    }

    [Fact]
    public async Task SaveLoadAndResetRoundTripPerUserWithinRegion()
    {
        var store = new AccountAvatarStore(Paths);
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();

        await store.SaveAvatarIdAsync(AccountRegion.International, userA, "  GINKGO ");
        await store.SaveAvatarIdAsync(AccountRegion.International, userB, "maple");

        Assert.Equal("ginkgo", await store.LoadAvatarIdAsync(AccountRegion.International, userA));
        Assert.Equal("maple", await store.LoadAvatarIdAsync(AccountRegion.International, userB));

        await store.SaveAvatarIdAsync(AccountRegion.International, userA, null);

        Assert.Null(await store.LoadAvatarIdAsync(AccountRegion.International, userA));
        Assert.Equal("maple", await store.LoadAvatarIdAsync(AccountRegion.International, userB));
    }

    [Fact]
    public async Task RegionsStayStrictlyIsolatedForSameUserId()
    {
        var store = new AccountAvatarStore(Paths);
        var userId = Guid.NewGuid();

        await store.SaveAvatarIdAsync(AccountRegion.China, userId, "pine");

        Assert.Equal("pine", await store.LoadAvatarIdAsync(AccountRegion.China, userId));
        Assert.Null(await store.LoadAvatarIdAsync(AccountRegion.International, userId));

        await store.SaveAvatarIdAsync(AccountRegion.International, userId, "plum");

        Assert.Equal("pine", await store.LoadAvatarIdAsync(AccountRegion.China, userId));
        Assert.Equal("plum", await store.LoadAvatarIdAsync(AccountRegion.International, userId));
        Assert.NotEqual(
            store.GetSettingsPath(AccountRegion.China),
            store.GetSettingsPath(AccountRegion.International));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"avatars\": \"invalid\"}")]
    public async Task CorruptJsonFallsBackToNullGracefully(string json)
    {
        var store = new AccountAvatarStore(Paths);
        var userId = Guid.NewGuid();
        var path = store.GetSettingsPath(AccountRegion.International);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json);

        Assert.Null(await store.LoadAvatarIdAsync(AccountRegion.International, userId));
    }

    public void Dispose() => TestHelpers.TryDelete(_root);
}
