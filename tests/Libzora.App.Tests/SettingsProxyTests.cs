using Avalonia.Controls;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task ProxyAutomaticallyChecksAfterTypingStopsAndSavesBeforeChecking() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "General");
        Assert.Null(scope.Window.FindControl<Button>("ProxyConnectivityButton"));
        scope.Set("_proxyConnectivityDelay", TimeSpan.FromMilliseconds(500));
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        string? checkedAddress = null;
        scope.Set("_proxyConnectivityCheck", (Func<string, CancellationToken, Task>)(async (address, token) =>
        {
            checkedAddress = address;
            Assert.Equal(address, (await new AppSettingsStore(scope.Paths).LoadAsync(token)).Translation.GoogleProxyAddress);
            Interlocked.Increment(ref calls);
            await completed.Task.WaitAsync(token);
        }));
        scope.Get<ToggleSwitch>("NetworkEnabledCheck").IsChecked = true;
        var proxy = scope.Get<TextBox>("NetworkProxyBox");
        proxy.Text = "http://127.0.0.1:7";
        await Task.Delay(300);
        proxy.Text = "http://127.0.0.1:7890";
        await Task.Delay(300);
        Assert.Equal(0, calls);
        await Until(() => calls == 1);
        Assert.Equal(proxy.Text, checkedAddress);
        await Render();
        var capsule = scope.Get<Border>("SettingsSavedCapsule");
        Assert.True(capsule.IsEffectivelyVisible);
        await Until(() => capsule.Opacity >= 0.99);
        Assert.Equal("正在检测代理连通性…", scope.Get<TextBlock>("SettingsSavedCapsuleText").Text);
        Assert.False(scope.Get<Control>("SettingsCapsuleCheckIcon").IsVisible);
        Capture(scope.Window, "proxy-auto-check-running");
        completed.SetResult();
        await Until(() => scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation") is null);
        Assert.Equal("代理连通性检测成功，设置完成。", scope.Get<TextBlock>("SettingsSavedCapsuleText").Text);
        Assert.True(capsule.IsEffectivelyVisible);
        await Until(() => capsule.Opacity >= 0.99);
        Assert.True(scope.Get<Control>("SettingsCapsuleCheckIcon").IsVisible);
        Assert.Contains(scope.Field<BackgroundTaskCenterService>("_backgroundTasks").GetSnapshot(),
            task => task.Title == "检查连通性" && task.Status == BackgroundTaskStatus.Succeeded);
        await Render();
        Capture(scope.Window, "proxy-auto-check-success");
        await Task.Delay(600);
        Assert.Equal(1, calls);
    });

    [Fact]
    public Task LoadingSavedProxyAndEditingWithNetworkDisabledDoNotCheck() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = true,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false,
            Translation = new BookTranslationSettings { GoogleProxyAddress = "http://127.0.0.1:7890" }
        });
        Assert.Null(scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation"));
        scope.Set("_proxyConnectivityDelay", TimeSpan.FromMilliseconds(50));
        var calls = 0;
        scope.Set("_proxyConnectivityCheck", (Func<string, CancellationToken, Task>)((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.CompletedTask;
        }));
        scope.Get<ToggleSwitch>("NetworkEnabledCheck").IsChecked = false;
        scope.Get<TextBox>("NetworkProxyBox").Text = "http://127.0.0.1:7891";
        await Until(() => scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation") is null);
        Assert.Equal(0, calls);
        Assert.Null(scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation"));
        Assert.Equal("请先开启“允许网络功能”。", scope.Get<TextBlock>("SettingsSavedCapsuleText").Text);
        Assert.True(scope.Get<Border>("SettingsSavedCapsule").IsVisible);
    });

    [Fact]
    public Task ProxyAutoCheckReportsFailureAndTimeoutAndChecksAgainAfterEdit() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<ToggleSwitch>("NetworkEnabledCheck").IsChecked = true;
        scope.Set("_proxyConnectivityDelay", TimeSpan.FromMilliseconds(50));
        scope.Set("_proxyConnectivityCheck", (Func<string, CancellationToken, Task>)((_, _) =>
            Task.FromException(new HttpRequestException("unreachable"))));
        var proxy = scope.Get<TextBox>("NetworkProxyBox");
        proxy.Text = "http://127.0.0.1:7890";
        await Until(() => scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation") is null);
        Assert.Equal("代理连通性检测失败，请检查代理地址和代理服务。",
            scope.Get<TextBlock>("SettingsSavedCapsuleText").Text);
        Assert.True(scope.Get<Border>("SettingsSavedCapsule").IsVisible);
        Assert.False(scope.Get<Control>("SettingsCapsuleCheckIcon").IsVisible);

        scope.Set("_proxyConnectivityTimeout", TimeSpan.FromMilliseconds(50));
        scope.Set("_proxyConnectivityCheck", (Func<string, CancellationToken, Task>)((_, token) =>
            Task.Delay(Timeout.Infinite, token)));
        proxy.Text = "http://127.0.0.1:7891";
        await Until(() => scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation") is null);
        Assert.Equal("代理连通性检测超时，请检查代理服务后重试。",
            scope.Get<TextBlock>("SettingsSavedCapsuleText").Text);
        Assert.True(scope.Get<Border>("SettingsSavedCapsule").IsVisible);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ClearingProxyOrDisablingNetworkCancelsAndIgnoresOldResult(bool disableNetwork) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<ToggleSwitch>("NetworkEnabledCheck").IsChecked = true;
        scope.Set("_proxyConnectivityDelay", TimeSpan.FromMilliseconds(50));
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scope.Set("_proxyConnectivityCheck", (Func<string, CancellationToken, Task>)(async (_, token) =>
        {
            started.SetResult(token);
            await completed.Task;
        }));
        var proxy = scope.Get<TextBox>("NetworkProxyBox");
        proxy.Text = "http://127.0.0.1:7890";
        var token = await started.Task;
        if (disableNetwork) scope.Get<ToggleSwitch>("NetworkEnabledCheck").IsChecked = false;
        else proxy.Text = " ";
        Assert.True(token.IsCancellationRequested);
        Assert.Null(scope.Field<CancellationTokenSource?>("_proxyConnectivityCancellation"));
        Assert.False(scope.Get<Border>("SettingsSavedCapsule").IsVisible);
        completed.SetResult();
        await Task.Delay(100);
        Assert.NotEqual("代理连通性检测成功，设置完成。", scope.Get<TextBlock>("SettingsSavedCapsuleText").Text);
    });
}
