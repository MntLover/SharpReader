using Libzora.Core;

namespace Libzora.ApplicationServices;

/// <summary>Serializes startup, reconfiguration and shutdown of the owned HTTP server.</summary>
public sealed class McpRuntimeCoordinator(IMcpProcessHost host)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (string Executable, string Root, string InstallationRoot, int Port, string Token)? _active;

    public async Task<McpRuntimeStatus> ApplyAsync(
        string executable, string root, string installationRoot, McpServerSettings settings,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!settings.Enabled || settings.Transport != "http")
            {
                await host.StopAsync(cancellationToken);
                _active = null;
                return new(File.Exists(executable) ? McpRuntimeState.Stopped : McpRuntimeState.NotInstalled);
            }
            if (!File.Exists(executable))
            {
                await host.StopAsync(cancellationToken);
                _active = null;
                return new(McpRuntimeState.NotInstalled);
            }
            if (string.IsNullOrWhiteSpace(settings.AccessToken))
            {
                await host.StopAsync(cancellationToken);
                _active = null;
                return new(McpRuntimeState.Failed, "MCP access token is required.");
            }

            var desired = (executable, root, installationRoot, settings.HttpPort, settings.AccessToken);
            if (_active != desired || !host.IsRunning)
            {
                await host.StopAsync(cancellationToken);
                _active = null;
                await host.StartAsync(executable, root, installationRoot, cancellationToken);
                _active = desired;
            }
            // Kestrel may take a moment to start. Check the owned process too,
            // so another application on the requested port is not mistaken for it.
            for (var attempt = 0; attempt < 30 && host.IsRunning; attempt++)
            {
                if (await host.ProbeAsync(settings.HttpPort, settings.AccessToken, cancellationToken))
                    return new(McpRuntimeState.Running);
                await Task.Delay(100, cancellationToken);
            }
            await host.StopAsync(cancellationToken);
            _active = null;
            return new(McpRuntimeState.Failed, "MCP service did not start; check whether the port is in use.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await StopAfterFailedStartAsync();
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await StopAfterFailedStartAsync();
            return new(McpRuntimeState.Failed, exception.Message);
        }
        finally { _gate.Release(); }
    }

    private async Task StopAfterFailedStartAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await host.StopAsync(timeout.Token);
            _active = null;
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The platform host retains its process handle so a later stop can retry.
        }
    }

    public async Task<McpRuntimeStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_active is not { } active || !host.IsRunning)
                return new(McpRuntimeState.Stopped);
            return await host.ProbeAsync(active.Port, active.Token, cancellationToken)
                ? new(McpRuntimeState.Running)
                : new(McpRuntimeState.Failed, "MCP connection failed.");
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { await host.StopAsync(cancellationToken); _active = null; }
        finally { _gate.Release(); }
    }
}
