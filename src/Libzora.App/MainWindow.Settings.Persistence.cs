using System.Globalization;
using Libzora.Infrastructure;

namespace Libzora;

/// <summary>
/// Settings debounce, flush and exit preparation.
/// </summary>
public partial class MainWindow
{
    private void CancelAppSettingsDebounce()
    {
        var pending = _appSettingsAutoSaveCancellation;
        _appSettingsAutoSaveCancellation = null;
        pending?.Cancel();
        // The debounce owns disposal, including when its save is already running.
    }

    private async Task DebounceAppSettingsAsync(CancellationTokenSource cancellation, int delayMilliseconds)
    {
        try
        {
            await Task.Delay(delayMilliseconds, cancellation.Token);
            if (!cancellation.IsCancellationRequested) await SaveAppSettingsCoreAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_appSettingsAutoSaveCancellation, cancellation))
                _appSettingsAutoSaveCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task<bool> FlushAppSettingsAsync()
    {
        do
        {
            CancelAppSettingsDebounce();
            // This also waits for any save already holding the gate. Cancelling
            // the debounce never cancels an in-flight disk write.
            if (!await SaveAppSettingsCoreAsync()) return false;
        } while (_appSettingsSavedVersion < _appSettingsEditVersion);
        return true;
    }

    private async Task<bool> PrepareSettingsForExitAsync()
    {
        if (!await FlushMcpSettingsAsync()) return false;
        if (!await FlushAppSettingsAsync()) return false;
        if (_s3SettingsSaveTask is { IsCompleted: false } saving && !await saving) return false;
        UpdateS3SettingsDraftState();
        if (!_s3SettingsDirty) return true;
        OpenSettingsExpander("Data", SettingsS3Expander);
        if (!await ConfirmAsync(T("同步设置尚未保存"),
                T("同步配置中有未保存的修改。返回设置可保存；继续退出将放弃这些修改。"), T("放弃修改并退出")))
            return false;
        PopulateS3SyncControls();
        return true;
    }

}
