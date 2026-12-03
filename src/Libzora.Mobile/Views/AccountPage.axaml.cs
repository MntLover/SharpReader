using Avalonia.Controls;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Mobile.Views;

public partial class AccountPage : UserControl, IShellPage
{
    private enum MembershipLoadState { Idle, Loading, Loaded, Unavailable, TimedOut }

    private readonly AccountService? _accounts;
    private readonly DeviceMembershipService? _membership;
    private readonly MobileShell? _shell;
    private readonly bool _registrationAvailable;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _register;
    private bool _busy;
    private bool _membershipLoading;
    private bool _presentingTrial;
    private bool _resetMode;
    private bool _emailCodeSent;
    private AccountStatus? _status;
    private DeviceFeatureStatus? _memberStatus;
    private MembershipLoadState _membershipState;
    private string _membershipError = "";
    private int _membershipGeneration;
    private CancellationTokenSource? _membershipCts;

    public TimeSpan MembershipLoadTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public AccountPage() => InitializeComponent();

    public AccountPage(AccountService accounts, MobileShell shell, DeviceMembershipService? membership = null,
        bool registrationAvailable = false)
    {
        _accounts = accounts;
        _membership = membership;
        _shell = shell;
        _registrationAvailable = registrationAvailable;
        InitializeComponent();
        accounts.DeviceInvalidated += OnDeviceInvalidated;
        KeyboardAvoidance.Attach(this, FormScroller, ActionBar);
        Loaded += async (_, _) =>
        {
            SetBusy(true);
            try
            {
                Present(await accounts.GetStatusAsync(validateSession: true, cancellationToken: _lifetime.Token));
                await LoadMembershipAsync(sectionOnly: false);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (!_lifetime.IsCancellationRequested)
                {
                    try { Present(await accounts.GetStatusAsync(cancellationToken: _lifetime.Token)); }
                    catch (Exception fallback) when (fallback is not OutOfMemoryException) { }
                    var localized = UiText.Localize(exception.Message);
                    ShowStatus(localized);
                    if (_status?.IsLoggedIn == true && _membership is not null && _memberStatus is null)
                    {
                        _membershipState = MembershipLoadState.Unavailable;
                        _membershipError = localized;
                        PresentMembershipState();
                    }
                }
            }
            finally { SetBusy(false); }
        };
    }

    private void OnDeviceInvalidated(object? sender, AccountDeviceInvalidatedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            if (_lifetime.IsCancellationRequested) return;
            try { Present(await _accounts!.GetStatusAsync(cancellationToken: _lifetime.Token)); ShowStatus(e.Message); }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        });

    private void Present(AccountStatus status)
    {
        if (_status?.User?.Id != status.User?.Id || _status?.Region != status.Region)
        {
            CancelMembershipLoad();
            _memberStatus = null;
            _membershipState = MembershipLoadState.Idle;
            _membershipError = "";
            TrialCard.IsVisible = false;
            DeviceListPanel.Children.Clear();
            _presentingTrial = true;
            try { TrialClaimSwitch.IsChecked = false; } finally { _presentingTrial = false; }
        }
        _status = status;
        if (status.User is null || status.User.EmailVerified) _emailCodeSent = false;
        ChinaRegionButton.Classes.Set("on", status.Region == AccountRegion.China);
        InternationalRegionButton.Classes.Set("on", status.Region == AccountRegion.International);
        RestartText.IsVisible = status.RequiresDataRestart;
        ServerUrlBox.Text = status.ServerUrl;
        AccountPanel.IsVisible = status.IsLoggedIn;
        SignInPanel.IsVisible = !status.IsLoggedIn;
        RegionPanel.IsVisible = !status.IsLoggedIn;
        ApplyResetMode();
        SignOutButton.IsVisible = status.IsLoggedIn;
        CloseAccountSection.IsVisible = status.IsLoggedIn;
        if (!status.IsLoggedIn)
        {
            CloseAccountFormBorder.IsVisible = false;
            ClosePasswordBox.Text = "";
            CloseConfirmationBox.Text = "";
        }
        MembershipPanel.IsVisible = status.IsLoggedIn && _membership is not null;
        ActivationPanel.IsVisible = true;
        UsernameText.Text = status.User?.Username;
        ServerText.Text = AccountRegions.DisplayName(status.Region) + " · " + status.ServerUrl;
        ExpiryText.Text = status.ExpiresAt is { } expiry ? $"会话有效至 {expiry.LocalDateTime:yyyy/MM/dd}" : "";
        if (status.IsLoggedIn) { ClearPasswords(); ClearRegistration(); ApplyResetMode(); }
        PresentEmailVerification();
        PresentMembershipState();
    }

    private void ApplyResetMode()
    {
        var pending = _registration.Pending is not null;
        ResetPanel.IsVisible = _resetMode && !pending;
        RegistrationCodePanel.IsVisible = pending;
        ServerAddressPanel.IsVisible = !pending;
        LoginIdentifierPanel.IsVisible = !pending;
        LoginPasswordPanel.IsVisible = !pending && !_resetMode;
        LoginModeButton.IsEnabled = !pending;
        RegisterModeButton.IsEnabled = !pending;
        SubmitButton.IsVisible = _status?.IsLoggedIn != true && !_resetMode && !pending;
        ForgotPasswordButton.IsVisible = _status?.IsLoggedIn != true && !_register && !_resetMode && !pending;
        ConfirmPasswordPanel.IsVisible = _register && !_resetMode && !pending;
        RegistrationEmailPanel.IsVisible = _register && !_resetMode && !pending;
        UpdateRegistrationCountdown();
        RegistrationNoticeBorder.IsVisible = _register && !_registrationAvailable && !_resetMode;
        SubmitButton.Content = _register
            ? (_registrationAvailable ? "发送注册验证码" : "注册暂未上线")
            : "登录";
        SubmitButton.IsEnabled = !_busy && !(_register && !_registrationAvailable);
    }

    private void PresentEmailVerification()
    {
        var user = _status?.User;
        var available = _status?.IsLoggedIn == true && user?.Email is not null;
        var verified = user?.EmailVerified == true;
        EmailVerifiedText.Text = available
            ? (verified ? "注册邮箱已验证。" : "注册邮箱尚未验证。验证后可找回密码。")
            : "此账号未设置注册邮箱，无法验证或找回密码。";
        SendEmailCodeButton.IsVisible = available && !verified && !_emailCodeSent;
        EmailCodePanel.IsVisible = available && !verified && _emailCodeSent;
    }

    private void SetBusy(bool value)
    {
        _busy = value;
        RegionPanel.IsEnabled = !value && _registration.Pending is null;
        SignInPanel.IsEnabled = !value;
        SubmitButton.IsEnabled = !value && !(_register && !_registrationAvailable);
        SignOutButton.IsEnabled = !value;
        CloseAccountSection.IsEnabled = !value;
        UpdateMembershipInteractiveState();
        UpdateRegistrationCountdown();
    }

    private void UpdateMembershipInteractiveState()
    {
        var interactive = !_busy && !_membershipLoading;
        MembershipPanel.IsEnabled = interactive;
        DevicesRetryButton.IsEnabled = interactive;
        MembershipRetryButton.IsEnabled = interactive;
        LifetimeRightsButton.IsEnabled = interactive;
        MembershipSectionRefreshButton.IsEnabled = interactive;
    }

    private async void OnRegionClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        var region = sender is Button { Name: nameof(InternationalRegionButton) } ? AccountRegion.International : AccountRegion.China;
        CancelMembershipLoad();
        SetBusy(true);
        _resetMode = false;
        ClearRegistration();
        _emailCodeSent = false;
        ClearPasswords();
        UsernameBox.Text = "";
        RegistrationEmailBox.Text = "";
        ShowStatus(null);
        try
        {
            Present(await _accounts.SelectRegionAsync(region, _lifetime.Token));
            Present(await _accounts.GetStatusAsync(validateSession: true, cancellationToken: _lifetime.Token));
            await LoadMembershipAsync(sectionOnly: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private void ShowStatus(string? message)
    {
        StatusText.Text = message;
        StatusText.IsVisible = !string.IsNullOrEmpty(message);
    }

    private void OnModeClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ClearRegistration();
        _register = sender is Button { Name: nameof(RegisterModeButton) };
        _resetMode = false;
        LoginModeButton.Classes.Set("on", !_register);
        RegisterModeButton.Classes.Set("on", _register);
        ApplyResetMode();
        LoginIdentifierLabel.Text = _register ? "用户名" : "用户名或邮箱";
        UsernameHintText.Text = _register ? "3–32 位字母、数字、点、下划线或连字符" : "使用用户名或邮箱登录同一个账号";
        UsernameBox.MaxLength = _register ? 32 : 254;
        ClearPasswords();
        ShowStatus(null);
    }

    private async void OnSubmitClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        if (_register && !_registrationAvailable)
        { ShowStatus("注册暂未上线。当前版本无需注册即可免费使用全部功能。"); return; }
        if (_register && PasswordBox.Text != ConfirmPasswordBox.Text)
        { ShowStatus("两次输入的密码不一致。"); return; }
        SetBusy(true);
        ShowStatus(_register ? "正在注册…" : "正在登录…");
        try
        {
            if (_register)
            {
                var pending = await _accounts.BeginRegistrationAsync(ServerUrlBox.Text ?? "", UsernameBox.Text ?? "",
                    PasswordBox.Text ?? "", RegistrationEmailBox.Text ?? "", ConfirmPasswordBox.Text ?? "", _lifetime.Token);
                BeginRegistrationVerification(pending);
                ShowStatus("验证码已发送，验证邮箱后才会创建账号并登录。");
                return;
            }
            Present(await _accounts.SignInAsync(ServerUrlBox.Text ?? "", UsernameBox.Text ?? "", PasswordBox.Text ?? "", cancellationToken: _lifetime.Token));
            ShowStatus("登录成功。");
            await LoadMembershipAsync(sectionOnly: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { ClearPasswords(); SetBusy(false); }
    }

    private async void OnSignOutClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        CancelMembershipLoad();
        SetBusy(true);
        ShowStatus("正在退出…");
        try
        {
            var revoked = await _accounts.SignOutAsync(_lifetime.Token);
            Present(await _accounts.GetStatusAsync(cancellationToken: _lifetime.Token));
            ShowStatus(revoked ? "已退出登录。" : "已在本机退出；服务器暂时不可用，远端会话将在到期后失效。");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private void OnOpenCloseAccountClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ClosePasswordBox.Text = "";
        CloseConfirmationBox.Text = "";
        CloseAccountFormBorder.IsVisible = true;
        ClosePasswordBox.Focus();
    }

    private void OnCancelCloseAccountClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        CloseAccountFormBorder.IsVisible = false;
        ClosePasswordBox.Text = "";
        CloseConfirmationBox.Text = "";
    }

    private async void OnConfirmCloseAccountClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        var currentPassword = ClosePasswordBox.Text ?? "";
        var confirmation = (CloseConfirmationBox.Text ?? "").Trim();
        if (confirmation != "注销账号" && !string.Equals(confirmation, "DELETE", StringComparison.OrdinalIgnoreCase))
        {
            ShowStatus("请输入“注销账号”确认文字。");
            return;
        }
        if (!AccountValidation.IsPassword(currentPassword))
        {
            ShowStatus("请输入当前密码。");
            return;
        }
        CancelMembershipLoad();
        SetBusy(true);
        ShowStatus("正在注销账号…");
        try
        {
            await _accounts.CloseAccountAsync(currentPassword, "停用账号", _lifetime.Token);
            CloseAccountFormBorder.IsVisible = false;
            ClosePasswordBox.Text = "";
            CloseConfirmationBox.Text = "";
            Present(await _accounts.GetStatusAsync(cancellationToken: _lifetime.Token));
            ShowStatus("账号已注销并退出登录。");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private async void OnForgotPasswordClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null || _register) return;
        var identifier = UsernameBox.Text?.Trim() ?? "";
        if (!AccountValidation.IsLogin(identifier)) { ShowStatus("请输入有效的用户名或邮箱。"); return; }
        SetBusy(true);
        ShowStatus("正在发送验证码…");
        try
        {
            await _accounts.RequestPasswordResetAsync(ServerUrlBox.Text ?? "", identifier, _lifetime.Token);
            _resetMode = true;
            ApplyResetMode();
            ResetCodeBox.Text = ""; ResetPasswordBox.Text = ""; ResetConfirmPasswordBox.Text = "";
            ShowStatus("若该账号已绑定邮箱，验证码已发送（15 分钟内有效）。请查收邮件并设置新密码。");
            ResetCodeBox.Focus();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private async void OnResetSubmitClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        if (ResetPasswordBox.Text != ResetConfirmPasswordBox.Text)
        { ShowStatus("两次输入的密码不一致。"); return; }
        SetBusy(true);
        ShowStatus("正在重置密码…");
        try
        {
            var user = await _accounts.ResetPasswordAsync(ServerUrlBox.Text ?? "", UsernameBox.Text ?? "",
                ResetCodeBox.Text ?? "", ResetPasswordBox.Text ?? "", ResetConfirmPasswordBox.Text ?? "", _lifetime.Token);
            UsernameBox.Text = user.Username;
            _resetMode = false;
            ApplyResetMode();
            ClearPasswords();
            ShowStatus("密码已重置，请使用新密码登录。");
            PasswordBox.Focus();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private void OnResetCancelClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _resetMode = false;
        ApplyResetMode();
        ResetCodeBox.Text = ""; ResetPasswordBox.Text = ""; ResetConfirmPasswordBox.Text = "";
        ShowStatus("已返回登录。");
    }

    private async void OnSendEmailCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        SetBusy(true);
        ShowStatus("正在发送邮箱验证码…");
        try
        {
            await _accounts.RequestEmailVerificationAsync(_lifetime.Token);
            _emailCodeSent = true;
            EmailCodeBox.Text = "";
            PresentEmailVerification();
            EmailCodeBox.Focus();
            ShowStatus("验证码已发送至注册邮箱（15 分钟内有效）。");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private async void OnConfirmEmailCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        SetBusy(true);
        ShowStatus("正在验证邮箱…");
        try
        {
            Present(await _accounts.ConfirmEmailVerificationAsync(EmailCodeBox.Text ?? "", _lifetime.Token));
            EmailCodeBox.Text = "";
            ShowStatus("邮箱验证成功。");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { ShowStatus(exception.Message); }
        finally { SetBusy(false); }
    }

    private void ClearPasswords()
    {
        PasswordBox.Text = ""; ConfirmPasswordBox.Text = "";
        ResetCodeBox.Text = ""; ResetPasswordBox.Text = ""; ResetConfirmPasswordBox.Text = "";
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => _shell?.GoBack();

    public void OnClosed()
    {
        if (_accounts is not null) _accounts.DeviceInvalidated -= OnDeviceInvalidated;
        CancelMembershipLoad();
        _lifetime.Cancel();
        ClearPasswords();
        ClearRegistration();
    }

    private void CancelMembershipLoad()
    {
        _membershipGeneration++;
        var cts = Interlocked.Exchange(ref _membershipCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
            cts.Dispose();
        }
        _membershipLoading = false;
        if (MembershipLoadingBar is not null) MembershipLoadingBar.IsVisible = false;
    }

    private Task LoadMembershipAsync() => LoadMembershipAsync(sectionOnly: false);

    private async Task LoadMembershipAsync(bool sectionOnly)
    {
        if (_membership is null || _status?.IsLoggedIn != true || !MembershipPanel.IsVisible) return;
        CancelMembershipLoad();
        var generation = ++_membershipGeneration;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        cts.CancelAfter(MembershipLoadTimeout);
        _membershipCts = cts;
        _membershipLoading = true;
        _membershipState = MembershipLoadState.Loading;
        _membershipError = "";
        MembershipLoadingBar.IsVisible = sectionOnly;
        UpdateMembershipInteractiveState();
        PresentMembershipState();

        try
        {
            var status = await _membership.RefreshAsync(cts.Token);
            if (_lifetime.IsCancellationRequested || generation != _membershipGeneration) return;
            var member = status.Membership;
            if (_status?.User?.Id != member.AccountId || _status.Region != member.Region) return;
            _memberStatus = status;
            _membershipState = MembershipLoadState.Loaded;
            _membershipError = "";
            PresentMembership(status);
            SetMembershipStatus("");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested || generation != _membershipGeneration) { }
        catch (OperationCanceledException)
        {
            _membershipState = MembershipLoadState.TimedOut;
            _membershipError = UiText.Get("读取会员信息超时，请重试。");
            SetMembershipStatus(_membershipError);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (_lifetime.IsCancellationRequested || generation != _membershipGeneration || _status?.IsLoggedIn != true) return;
            _membershipState = MembershipLoadState.Unavailable;
            _membershipError = UiText.Localize(error.Message);
            SetMembershipStatus(_membershipError);
        }
        finally
        {
            if (ReferenceEquals(_membershipCts, cts)) _membershipCts = null;
            cts.Dispose();
            if (generation == _membershipGeneration)
            {
                _membershipLoading = false;
                MembershipLoadingBar.IsVisible = false;
                UpdateMembershipInteractiveState();
                PresentMembershipState();
            }
        }
    }

    private void PresentMembership(DeviceFeatureStatus status)
    {
        var member = status.Membership;
        var tier = MemberEntitlements.EffectiveTier(member, DateTimeOffset.UtcNow);
        MembershipSummary.Text = $"{MemberEntitlements.TierName(tier)} · 已登录 {member.LoggedInDeviceCount}/{member.DeviceLimit} 台\n"
            + (status.CanUseFeatures ? "自备 S3 / WebDAV 多端同步已解锁" : "Free 不支持多端同步")
            + "\n所有方案均不提供官方云同步。"
            + (tier != "lifetime" && member.FeatureExpiresAt is { } expiry
                ? expiry > DateTimeOffset.UtcNow
                    ? $"\n试用订阅有效至 {expiry.LocalDateTime:yyyy/MM/dd}"
                        + (MemberEntitlements.TrialRenewalReminder(expiry, DateTimeOffset.UtcNow) is not null
                            ? "\n" + MemberEntitlements.TrialRenewalMessage(expiry, DateTimeOffset.UtcNow) : "")
                    : "\n" + MemberEntitlements.TrialExpiryMessage(expiry, DateTimeOffset.UtcNow)
                : "");
        PresentTrial(member);
        DeviceListPanel.Children.Clear();
        foreach (var device in status.Devices.Where(item => item.State == "active"))
        {
            var row = new StackPanel { Spacing = 5 };
            row.Children.Add(new TextBlock { Text = device.Name + (device.DeviceId == status.CurrentDeviceId ? "（当前设备）" : ""), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            row.Children.Add(new TextBlock { Text = $"{device.Platform} · 最近访问 {device.LastSeenAt.LocalDateTime:MM/dd HH:mm}", FontSize = 11 });
            var button = new Button { Content = "踢出设备", Tag = device.DeviceId }; button.Classes.Add("secondary"); button.Click += OnKickDeviceClick;
            row.Children.Add(button); DeviceListPanel.Children.Add(row);
        }
    }

    private void PresentMembershipState()
    {
        var failed = _membershipState is MembershipLoadState.Unavailable or MembershipLoadState.TimedOut;
        var timedOut = _membershipState == MembershipLoadState.TimedOut;
        var regionName = UiText.Get(AccountRegions.DisplayName(_status?.Region ?? AccountRegion.International));

        if (_memberStatus is { } status)
        {
            var member = status.Membership;
            var tier = MemberEntitlements.EffectiveTier(member, DateTimeOffset.UtcNow);
            var remaining = Math.Max(0, member.DeviceLimit - member.LoggedInDeviceCount);
            var capacitySummary = remaining > 0
                ? UiText.Get("还可登录 {0} 台设备", remaining)
                : UiText.Get("设备名额已满");
            DevicesHeaderText.Text = UiText.Get("已登录设备 · {0} 台", member.LoggedInDeviceCount);
            DevicesStatusText.Text = failed
                ? UiText.Get(timedOut ? "设备信息读取超时" : "设备信息暂不可用")
                : UiText.Get("{0} / {1} 台 · {2}", member.LoggedInDeviceCount, member.DeviceLimit, capacitySummary);
            PlansRegionText.Text = $"{UiText.Get("会员方案")} · {regionName} · {FormatPlanSummary(tier, member.FeatureExpiresAt)}";
            AccountMembershipStateText.IsVisible = false;
            AccountMembershipStateText.Text = "";
        }
        else
        {
            DevicesHeaderText.Text = UiText.Get("已登录设备");
            DevicesStatusText.Text = _membershipState switch
            {
                MembershipLoadState.TimedOut => UiText.Get("设备信息读取超时"),
                MembershipLoadState.Unavailable => UiText.Get("设备信息暂不可用"),
                _ => UiText.Get("正在读取设备信息…")
            };
            PlansRegionText.Text = $"{UiText.Get("会员方案")} · {regionName}";
            if (_status?.IsLoggedIn == true && _membership is not null)
            {
                var summary = _membershipState switch
                {
                    MembershipLoadState.TimedOut => UiText.Get("会员信息读取超时"),
                    MembershipLoadState.Unavailable => UiText.Get("会员信息暂不可用"),
                    _ => UiText.Get("正在读取会员信息…")
                };
                MembershipSummary.Text = summary;
                AccountMembershipStateText.Text = summary;
                AccountMembershipStateText.IsVisible = true;
            }
            else
            {
                AccountMembershipStateText.Text = "";
                AccountMembershipStateText.IsVisible = false;
            }
        }

        DevicesRetryButton.IsVisible = failed;
        MembershipRetryButton.IsVisible = failed;
        SetMembershipStatus(failed ? _membershipError : "");
    }

    private static string FormatPlanSummary(string tier, DateTimeOffset? featureExpiresAt)
    {
        if (tier == "lifetime") return UiText.Get("永久买断");
        if (tier == "trial")
        {
            var days = MemberEntitlements.TrialRemainingDays(featureExpiresAt, DateTimeOffset.UtcNow);
            if (days is > 1) return UiText.Get("试用剩余 {0} 天", days.Value);
            return UiText.Get("试用不足 1 天");
        }
        return "Free";
    }

    private void SetMembershipStatus(string message)
    {
        MembershipStatus.Text = message;
        MembershipStatus.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private async void OnMembershipRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _membershipLoading) return;
        await LoadMembershipAsync(sectionOnly: true);
    }

    private async void OnKickDeviceClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _membershipLoading || _membership is null || sender is not Button { Tag: Guid device }) return;
        if (_shell is not null && !await _shell.ConfirmAsync("踢出设备", "此设备将退出登录并释放名额。", "踢出")) return;
        CancelMembershipLoad();
        SetBusy(true);
        try
        {
            await _membership.KickAsync(device, _lifetime.Token);
            Present(await _accounts!.GetStatusAsync(cancellationToken: _lifetime.Token));
            await LoadMembershipAsync(sectionOnly: false);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { SetMembershipStatus(UiText.Localize(error.Message)); }
        finally { SetBusy(false); }
    }

    private void PresentTrial(AccountMembership member)
    {
        var tier = MemberEntitlements.EffectiveTier(member, DateTimeOffset.UtcNow);
        var active = tier == "trial" && member.TrialClaimed && member.TrialExpiresAt is { } until && until > DateTimeOffset.UtcNow;
        TrialCard.IsVisible = tier != "lifetime" && (member.TrialAvailable || active);
        _presentingTrial = true;
        try
        {
            TrialClaimSwitch.IsChecked = member.TrialClaimed;
            TrialClaimSwitch.IsEnabled = tier == "free" && member.TrialAvailable && !member.TrialClaimed;
        }
        finally { _presentingTrial = false; }
        TrialStatusText.IsVisible = active;
        TrialStatusText.Text = active
            ? $"试用期至 {member.TrialExpiresAt!.Value.LocalDateTime:yyyy/MM/dd}，到期只停用同步，不删除本地或自备存储数据；可购买永久买断继续使用。"
            : "";
    }

    private async void OnTrialClaimChanged(object? sender, RoutedEventArgs e)
    {
        if (_presentingTrial || _busy || _membershipLoading || _membership is null || _status?.IsLoggedIn != true
            || TrialClaimSwitch.IsChecked != true) return;
        CancelMembershipLoad();
        SetBusy(true);
        SetMembershipStatus("正在领取免费试用…");
        try
        {
            var member = await _membership.ClaimTrialAsync(_lifetime.Token);
            if (_status?.User?.Id != member.AccountId || _status.Region != member.Region) return;
            await LoadMembershipAsync(sectionOnly: false);
            SetMembershipStatus("7 天试用已开通，可使用自备 S3 / WebDAV 同步书籍、阅读进度、书签和批注。");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _presentingTrial = true;
            try { TrialClaimSwitch.IsChecked = false; } finally { _presentingTrial = false; }
            SetMembershipStatus(UiText.Localize(error.Message));
        }
        finally { SetBusy(false); }
    }
}
