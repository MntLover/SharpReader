using Avalonia.Interactivity;
using Avalonia.Threading;
using Libzora.Core;

namespace Libzora;

public partial class AccountCenterView
{
    private readonly AccountRegistrationProgress _registration = new();
    private DispatcherTimer? _registrationTimer;

    private void BeginRegistrationVerification(AccountRegistrationPending pending)
    {
        if (_lifetime.IsCancellationRequested) return;
        _registration.Update(pending, DateTimeOffset.UtcNow);
        RegistrationCodeBox.Text = "";
        _registrationTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
            (_, _) => UpdateRegistrationCountdown());
        _registrationTimer.Start();
        ApplyResetMode();
        RegistrationCodeBox.Focus();
    }

    private void ClearRegistration()
    {
        _registration.Clear();
        _registrationTimer?.Stop();
        RegistrationCodeBox.Text = "";
    }

    private void UpdateRegistrationCountdown()
    {
        if (_lifetime.IsCancellationRequested) { _registrationTimer?.Stop(); return; }
        if (RegistrationCodePanel is null || _registration.Pending is null) return;
        var now = DateTimeOffset.UtcNow;
        var expired = _registration.IsExpired(now);
        var seconds = _registration.RemainingSeconds(now);
        var cooldown = _registration.ResendSeconds(now);
        RegistrationCountdownText.Text = expired
            ? UiText.Get("注册验证已过期，请返回修改并重新注册。")
            : UiText.Get("验证码剩余 {0:00}:{1:00}", seconds / 60, seconds % 60);
        RegistrationConfirmButton.IsEnabled = !_busy && !expired;
        RegistrationResendButton.IsEnabled = !_busy && !expired && cooldown == 0;
        RegistrationResendButton.Content = cooldown > 0
            ? UiText.Get("{0} 秒后可重新发送", cooldown) : UiText.Get("重新发送验证码");
        RegistrationBackButton.IsEnabled = !_busy;
        RegionPanel.IsEnabled = !_busy && _registration.Pending is null;
    }

    private async void OnRegistrationConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null || _registration.Pending is not { } pending) return;
        if (_registration.IsExpired(DateTimeOffset.UtcNow))
        { UpdateRegistrationCountdown(); return; }
        SetBusy(true);
        SetAccountStatus(UiText.Get("正在验证邮箱…"));
        try
        {
            var status = await _accounts.ConfirmRegistrationAsync(pending.RegistrationId, RegistrationCodeBox.Text ?? "", _lifetime.Token);
            ClearRegistration();
            Present(status);
            await AwaitAvatarOperationSafeAsync();
            ClearPasswords();
            SetAccountStatus(UiText.Get("登录成功。"));
            await LoadMembershipAsync(sectionOnly: false);
            if (_status?.IsLoggedIn == true && _memberStatus is { } member)
                AccountSignedIn?.Invoke(this, new(_status, member.Membership));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { SetAccountStatus(UiText.Localize(error.Message), isError: true); }
        finally { RegistrationCodeBox.Text = ""; SetBusy(false); }
    }

    private async void OnRegistrationResendClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null || _registration.Pending is not { } pending) return;
        if (_registration.IsExpired(DateTimeOffset.UtcNow) || _registration.ResendSeconds(DateTimeOffset.UtcNow) > 0)
        { UpdateRegistrationCountdown(); return; }
        SetBusy(true);
        try
        {
            BeginRegistrationVerification(await _accounts.ResendRegistrationAsync(pending.RegistrationId, _lifetime.Token));
            SetAccountStatus(UiText.Get("验证码已重新发送，旧验证码已失效。"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { SetAccountStatus(UiText.Localize(error.Message), isError: true); }
        finally { SetBusy(false); }
    }

    private void OnRegistrationBackClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ClearRegistration();
        ClearPasswords();
        ApplyResetMode();
        RegionPanel.IsEnabled = true;
        SetAccountStatus(UiText.Get("可修改注册信息后重新发送验证码。"));
        RegistrationEmailBox.Focus();
    }
}
