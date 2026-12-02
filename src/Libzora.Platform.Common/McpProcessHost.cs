using System.Diagnostics;
using System.Net.Http.Headers;
using Libzora.Core;

namespace Libzora.Platform.Common;

/// <summary>Owns only the sidecar process this adapter started.</summary>
public sealed class McpProcessHost : IMcpProcessHost
{
    private Process? _process;
    private string _instance = string.Empty;
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(1)
    };

    public bool IsRunning
    {
        get
        {
            try { return _process is { HasExited: false }; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public Task StartAsync(string executable, string root, string installationRoot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_process is not null) throw new InvalidOperationException("The MCP process is already owned.");
        _instance = Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
        };
        start.ArgumentList.Add("--http");
        start.ArgumentList.Add("--parent-stdin");
        start.ArgumentList.Add("--root");
        start.ArgumentList.Add(root);
        start.ArgumentList.Add("--installation-root");
        start.ArgumentList.Add(installationRoot);
        start.Environment["LIBZORA_MCP_INSTANCE"] = _instance;
        var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the MCP service.");
        _process = process;
        // Drain both streams without retaining messages that might include user data.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return Task.CompletedTask;
    }

    public async Task<bool> ProbeAsync(int port, string accessToken, CancellationToken cancellationToken)
    {
        if (!IsRunning) return false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/health");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await Client.SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode &&
                string.Equals(await response.Content.ReadAsStringAsync(cancellationToken), "libzora-mcp:" + _instance, StringComparison.Ordinal);
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        if (process is null) return;
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Keep the handle on an unconfirmed stop so the owner can retry
            // and migration is never told the process exited.
            throw;
        }
        _process = null;
        _instance = string.Empty;
        process.Dispose();
    }
}
