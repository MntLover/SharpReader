using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

public partial class MainWindow
{
    private CancellationTokenSource? _proxyConnectivityCancellation;
    private int? _proxyConnectivityCapsuleSequence;
    private TimeSpan _proxyConnectivityDelay = TimeSpan.FromSeconds(3);
    private TimeSpan _proxyConnectivityTimeout = TimeSpan.FromSeconds(15);
    private Func<string, CancellationToken, Task> _proxyConnectivityCheck = ProxyConnectivityService.CheckAsync;

    private void CancelProxyConnectivityCheck()
    {
        // The pending/running check owns disposal. Detaching it first prevents
        // late results for the old address from changing the new address's UI.
        var previous = _proxyConnectivityCancellation;
        _proxyConnectivityCancellation = null;
        previous?.Cancel();
        HideProxyConnectivityCapsule();
    }

    private void HideProxyConnectivityCapsule()
    {
        if (_proxyConnectivityCapsuleSequence == _settingsCapsuleSequence)
        {
            // Only dismiss our progress notice, leaving newer feedback alone.
            _settingsCapsuleSequence++;
            SettingsSavedCapsule.Opacity = 0;
            SettingsSavedCapsule.IsVisible = false;
        }
        _proxyConnectivityCapsuleSequence = null;
    }

    private void ScheduleProxyConnectivityCheck()
    {
        CancelProxyConnectivityCheck();
        // Loading persisted settings and clearing the address never issue a
        // network request. An edit with network disabled only shows feedback.
        if (_suppressAppSettingsAutoSave || !_appSettingsAutoSaveConfigured
            || string.IsNullOrWhiteSpace(NetworkProxyBox.Text)
            || _s3SyncExitInProgress || _lifetimeCancellation.IsCancellationRequested) return;

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
        _proxyConnectivityCancellation = cancellation;
        _ = CheckProxyConnectivityAfterTypingAsync(NetworkProxyBox.Text!, cancellation);
    }

    private async Task CheckProxyConnectivityAfterTypingAsync(string address, CancellationTokenSource cancellation)
    {
        bool IsCurrent() => ReferenceEquals(_proxyConnectivityCancellation, cancellation)
            && !_s3SyncExitInProgress && !_lifetimeCancellation.IsCancellationRequested;
        try
        {
            await Task.Delay(_proxyConnectivityDelay, cancellation.Token);
            if (!IsCurrent() || !await FlushAppSettingsAsync() || !IsCurrent()) return;
            if (NetworkEnabledCheck.IsChecked == false)
            {
                ShowSettingsCapsule(T("请先开启“允许网络功能”。"), 4000);
                return;
            }
            cancellation.CancelAfter(_proxyConnectivityTimeout);
            ShowSettingsCapsule(T("正在检测代理连通性…"),
                (int)_proxyConnectivityTimeout.TotalMilliseconds + 1000);
            _proxyConnectivityCapsuleSequence = _settingsCapsuleSequence;
            await RunTrackedTaskAsync(T("检查连通性"), BackgroundTaskKind.Other, async (context, token) =>
            {
                context.ReportLocalizedProgress(() => T("正在检测代理连通性…"));
                await _proxyConnectivityCheck(address, token);
                return true;
            }, cancellation.Token, allowRetry: false, localizedTitleFactory: () => T("检查连通性"));
            if (!IsCurrent() || cancellation.IsCancellationRequested) return;
            ShowSettingsCapsule(T("代理连通性检测成功，设置完成。"), 4000, success: true);
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent()) ShowSettingsCapsule(T("代理连通性检测超时，请检查代理服务后重试。"), 4000);
        }
        catch (Exception)
        {
            if (IsCurrent()) ShowSettingsCapsule(T("代理连通性检测失败，请检查代理地址和代理服务。"), 4000);
        }
        finally
        {
            if (ReferenceEquals(_proxyConnectivityCancellation, cancellation))
            {
                _proxyConnectivityCancellation = null;
                HideProxyConnectivityCapsule();
            }
            cancellation.Dispose();
        }
    }
}
