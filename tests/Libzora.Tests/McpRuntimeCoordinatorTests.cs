using Libzora.ApplicationServices;
using Libzora.Core;

namespace Libzora.Tests;

public sealed class McpRuntimeCoordinatorTests
{
    [Fact]
    public async Task AppliesChangesAndStopsOnlyItsOwnedProcess()
    {
        var directory = TestHelpers.CreateTempDirectory();
        try
        {
            var executable = Path.Combine(directory, "server");
            await File.WriteAllTextAsync(executable, "fixture");
            var host = new FakeHost();
            var coordinator = new McpRuntimeCoordinator(host);
            var settings = new McpServerSettings { Enabled = true, Transport = "http", HttpPort = 8765, AccessToken = "first" };

            Assert.Equal(McpRuntimeState.Running, (await coordinator.ApplyAsync(executable, directory, directory, settings)).State);
            Assert.Equal(1, host.Starts);
            Assert.Equal(McpRuntimeState.Running, (await coordinator.ApplyAsync(executable, directory, directory, settings)).State);
            Assert.Equal(1, host.Starts);
            Assert.Equal(McpRuntimeState.Running, (await coordinator.ApplyAsync(executable, directory, directory, settings with { AccessToken = "rotated" })).State);
            Assert.Equal(2, host.Starts);
            Assert.Equal(McpRuntimeState.Running, (await coordinator.CheckAsync()).State);
            Assert.Equal(McpRuntimeState.Stopped, (await coordinator.ApplyAsync(executable, directory, directory, settings with { Enabled = false })).State);
            Assert.False(host.IsRunning);
        }
        finally { TestHelpers.TryDelete(directory); }
    }

    [Fact]
    public async Task MissingExecutableNeverStartsAProcess()
    {
        var host = new FakeHost();
        var coordinator = new McpRuntimeCoordinator(host);
        var result = await coordinator.ApplyAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), "root", "root",
            new McpServerSettings { Enabled = true, Transport = "http", AccessToken = "token" });
        Assert.Equal(McpRuntimeState.NotInstalled, result.State);
        Assert.Equal(0, host.Starts);
    }

    [Fact]
    public async Task FailedStartCleansUpAnyStartedProcess()
    {
        var directory = TestHelpers.CreateTempDirectory();
        try
        {
            var executable = Path.Combine(directory, "server");
            await File.WriteAllTextAsync(executable, "fixture");
            var host = new FakeHost { NeverReady = true };
            var coordinator = new McpRuntimeCoordinator(host);
            var result = await coordinator.ApplyAsync(executable, directory, directory,
                new McpServerSettings { Enabled = true, Transport = "http", HttpPort = 8765, AccessToken = "token" });
            Assert.Equal(McpRuntimeState.Failed, result.State);
            Assert.True(host.Stops > 0);
            Assert.False(host.IsRunning);
        }
        finally { TestHelpers.TryDelete(directory); }
    }

    private sealed class FakeHost : IMcpProcessHost
    {
        public bool IsRunning { get; private set; }
        public int Starts { get; private set; }
        public int Stops { get; private set; }
        public bool NeverReady { get; init; }
        public Task StartAsync(string executable, string root, string installationRoot, CancellationToken cancellationToken)
        {
            Starts++;
            IsRunning = true;
            return Task.CompletedTask;
        }
        public Task<bool> ProbeAsync(int port, string accessToken, CancellationToken cancellationToken) =>
            Task.FromResult(IsRunning && !NeverReady);
        public Task StopAsync(CancellationToken cancellationToken) { Stops++; IsRunning = false; return Task.CompletedTask; }
    }
}
