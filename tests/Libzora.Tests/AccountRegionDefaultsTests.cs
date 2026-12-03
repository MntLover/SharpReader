using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Tests;

public sealed class AccountRegionDefaultsTests : IDisposable
{
    private readonly string _root = TestHelpers.CreateTempDirectory();
    private AppPaths Paths => new(_root);

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("{\"activeRegion\":null}")]
    [InlineData("{\"activeRegion\":99}")]
    [InlineData("{\"activeRegion\":\"China\"}")]
    public async Task MissingOrInvalidSelectionDefaultsToInternationalWithoutWritingSettings(string? json)
    {
        var paths = Paths;
        var settingsPath = Path.Combine(paths.Data, "account-session.json");
        if (json is not null)
        {
            paths.EnsureDirectories();
            await File.WriteAllTextAsync(settingsPath, json);
        }

        var region = AccountRegionPaths.ReadActiveRegion(paths);
        Assert.Equal(AccountRegion.International, region);
        var regional = AccountRegionPaths.ForRegion(paths, region);
        Assert.Equal(Path.Combine(paths.Root, "regions", "international"), regional.Root);
        Assert.Equal(paths.InstallationRoot, regional.InstallationRoot);
        using var accounts = new AccountService(paths, new TestHelpers.PlaintextSecretProtector());
        var status = await accounts.GetStatusAsync();
        Assert.Equal(region, status.Region);
        Assert.Equal(AccountRegions.DefaultServerUrl(region), status.ServerUrl);
        Assert.False(status.IsLoggedIn);
        if (json is null) Assert.False(File.Exists(settingsPath));
        else Assert.Equal(json, await File.ReadAllTextAsync(settingsPath));
        Assert.False(Directory.Exists(regional.Root));
    }

    [Theory]
    [InlineData(AccountRegion.China)]
    [InlineData(AccountRegion.International)]
    public async Task SavedSelectionAndCustomConnectionRemainUnchanged(AccountRegion region)
    {
        var paths = Paths;
        paths.EnsureDirectories();
        var settingsPath = Path.Combine(paths.Data, "account-session.json");
        const string endpoint = "https://custom.example.invalid";
        var json = JsonSerializer.Serialize(new
        {
            activeRegion = region,
            connections = new[] { new { region, serverUrl = endpoint, protectedSession = "", usesDefaultServerUrl = false } }
        });
        await File.WriteAllTextAsync(settingsPath, json);

        Assert.Equal(region, AccountRegionPaths.ReadActiveRegion(paths));
        using var accounts = new AccountService(paths, new TestHelpers.PlaintextSecretProtector());
        var status = await accounts.GetStatusAsync();
        Assert.Equal(region, status.Region);
        Assert.Equal(endpoint, status.ServerUrl);
        Assert.Equal(json, await File.ReadAllTextAsync(settingsPath));
        if (region == AccountRegion.China) Assert.Same(paths, AccountRegionPaths.ForRegion(paths, region));
        else Assert.Equal(Path.Combine(paths.Root, "regions", "international"), AccountRegionPaths.ForRegion(paths, region).Root);
    }

    [Fact]
    public void ClientStatusAndEndpointDefaultsAreInternational()
    {
        Assert.Equal(AccountRegion.International, new AccountStatus("", null, null).Region);
        Assert.Equal(AccountRegions.DefaultServerUrl(AccountRegion.International), AccountService.DefaultServerUrl);
        // Persisted numeric identifiers cannot change when the initial choice does.
        Assert.Equal(0, (int)AccountRegion.China);
        Assert.Equal(1, (int)AccountRegion.International);
    }

    public void Dispose() => TestHelpers.TryDelete(_root);
}
