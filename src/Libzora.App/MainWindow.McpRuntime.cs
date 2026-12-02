using Avalonia.Interactivity;
using Avalonia.Threading;
using Libzora.ApplicationServices;
using Libzora.Core;

namespace Libzora;

public partial class MainWindow
{
    private readonly McpRuntimeCoordinator? _mcpRuntime;
    private McpRuntimeStatus? _mcpRuntimeStatus;
    private int _mcpRuntimeGeneration;
    private bool _mcpRuntimeStoppedForClose;
    private bool _mcpEarlyCloseInProgress;
    private DispatcherTimer? _mcpStatusTimer;
    private bool _mcpStatusProbeInProgress;

    private async Task RefreshMcpLiveStatusAsync()
    {
        if (_mcpRuntime is null || _mcpStatusProbeInProgress || !_mcpSettingsInitialized ||
            ReadMcpSettingsFromControls().Transport != McpHttpTransport) return;
        _mcpStatusProbeInProgress = true;
        var generation = _mcpRuntimeGeneration;
        try
        {
            var status = await _mcpRuntime.CheckAsync(_lifetimeCancellation.Token);
            if (generation != _mcpRuntimeGeneration) return;
            _mcpRuntimeStatus = status;
            RefreshMcpExecutableStatus();
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            if (generation == _mcpRuntimeGeneration)
            {
                _mcpRuntimeStatus = new(McpRuntimeState.Failed);
                RefreshMcpExecutableStatus();
            }
        }
        finally { _mcpStatusProbeInProgress = false; }
    }

    private void StartMcpStatusMonitoring()
    {
        if (_mcpRuntime is null) return;
        if (_mcpStatusTimer is null)
        {
            _mcpStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _mcpStatusTimer.Tick += (_, _) =>
            {
                if (SettingsMcpExpander.IsEffectivelyVisible && SettingsMcpExpander.IsExpanded)
                    _ = RefreshMcpLiveStatusAsync();
            };
        }
        _mcpStatusTimer.Start();
        _ = RefreshMcpLiveStatusAsync();
    }

    private async Task ApplyMcpRuntimeAsync(McpServerSettings settings)
    {
        if (_mcpRuntime is null) return;
        var generation = ++_mcpRuntimeGeneration;
        _mcpRuntimeStoppedForClose = false;
        var executable = ResolveMcpExecutablePath();
        _mcpRuntimeStatus = new(McpRuntimeState.Starting);
        if (_mcpSettingsInitialized) RefreshMcpExecutableStatus();
        McpRuntimeStatus result;
        try
        {
            result = await _mcpRuntime.ApplyAsync(
                executable, _paths.Root, _paths.InstallationRoot, settings, _lifetimeCancellation.Token);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { return; }
        catch (Exception exception) { result = new(McpRuntimeState.Failed, exception.Message); }
        if (generation != _mcpRuntimeGeneration) return;
        _mcpRuntimeStatus = result;
        if (_mcpSettingsInitialized) RefreshMcpExecutableStatus();
    }

    private async void McpTestConnectionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!await FlushMcpSettingsAsync()) return;
        if (ReadMcpSettingsFromControls().Transport == McpStdioTransport)
        {
            SetLocalizedStatusText(McpSettingsStatusText, () => T("stdio 模式由客户端启动，请在客户端检查连接。"));
            return;
        }
        if (_mcpRuntime is null) return;
        var generation = _mcpRuntimeGeneration;
        try
        {
            var status = await _mcpRuntime.CheckAsync(_lifetimeCancellation.Token);
            if (generation != _mcpRuntimeGeneration) return;
            _mcpRuntimeStatus = status;
            RefreshMcpExecutableStatus();
            SetLocalizedStatusText(McpSettingsStatusText, () => status.State == McpRuntimeState.Running
                ? T("MCP 服务运行中") : T("MCP 连接检查失败"));
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            if (generation != _mcpRuntimeGeneration) return;
            _mcpRuntimeStatus = new(McpRuntimeState.Failed);
            RefreshMcpExecutableStatus();
            SetLocalizedStatusText(McpSettingsStatusText, () => T("MCP 连接检查失败"));
        }
    }

    private async Task StopMcpRuntimeAsync()
    {
        if (_mcpRuntime is null) return;
        _mcpRuntimeGeneration++;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await _mcpRuntime.StopAsync(timeout.Token); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            _mcpRuntimeStatus = new(McpRuntimeState.Failed);
            throw new InvalidOperationException("MCP service did not stop within the timeout.");
        }
        _mcpRuntimeStoppedForClose = true;
        _mcpRuntimeStatus = new(McpRuntimeState.Stopped);
    }

    private async Task StopMcpAfterRegionChangeAsync()
    {
        try { await StopMcpRuntimeAsync(); }
        catch (Exception) { _mcpRuntimeStatus = new(McpRuntimeState.Failed); }
    }

    private async Task CompleteEarlyMcpCloseAsync()
    {
        if (_mcpEarlyCloseInProgress) return;
        _mcpEarlyCloseInProgress = true;
        try
        {
            await StopMcpRuntimeAsync();
            Close();
        }
        catch (Exception exception)
        {
            ShowSettingsCapsule(T("退出前保存失败：{0}", UiText.Localize(exception.Message)), 4000);
        }
        finally { _mcpEarlyCloseInProgress = false; }
    }
}
