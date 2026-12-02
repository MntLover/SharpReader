namespace Libzora.Core;

public enum McpRuntimeState { NotInstalled, Stopped, Starting, Running, Failed }

public sealed record McpRuntimeStatus(McpRuntimeState State, string? Detail = null);

/// <summary>Platform adapter for the desktop-owned local MCP HTTP process.</summary>
public interface IMcpProcessHost
{
    bool IsRunning { get; }
    Task StartAsync(string executable, string root, string installationRoot, CancellationToken cancellationToken);
    Task<bool> ProbeAsync(int port, string accessToken, CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
