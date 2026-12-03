using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

public partial class AccountCenterView : UserControl, IDisposable
{
    private readonly AccountService? _accounts;
    private readonly DeviceMembershipService? _membership;
    private readonly bool _registrationAvailable;
    private readonly CancellationTokenSource _lifetime = new();
    private AccountStatus? _status;
    private DeviceFeatureStatus? _memberStatus;
    private bool _busy;
    private bool _presenting;
    private bool _resetMode;
    private bool _emailCodeSent;
    private Task? _refreshTask;

    internal event EventHandler<AccountStateChangedEventArgs>? AccountStateChanged;
    // Authentication notification only; never requests provider selection or sync.
    internal event EventHandler<AccountStateChangedEventArgs>? AccountSignedIn;

    /// <summary>Design-time constructor; the form stays disabled without an account service.</summary>
    public AccountCenterView()
    {
        InitializeComponent();
        _registrationAvailable = false;
        PresentPlanBenefits();
        MembershipAvatarIcon.Data = AccountVisuals.User;
        MembershipStatus.IsVisible = false;
        MembershipStatusBanner.IsVisible = false;
        SizeChanged += (_, args) => ApplyResponsiveLayout(args.NewSize.Width);
        PresentMembershipState();
    }

    public AccountCenterView(AccountService accounts, DeviceMembershipService? membership = null,
        bool registrationAvailable = false) : this()
    {
        _registrationAvailable = registrationAvailable;
        _accounts = accounts;
        _membership = membership;
        PresentPlanBenefits();
        PresentMembershipState();
        accounts.DeviceInvalidated += OnDeviceInvalidated;
        UiText.LanguageChanged += OnLanguageChanged;
        AttachedToVisualTree += async (_, _) => await RefreshAsync();
        DetachedFromVisualTree += (_, _) => Deactivate();
    }

    internal Task RefreshAsync()
    {
        if (_lifetime.IsCancellationRequested || _accounts is null) return Task.CompletedTask;
        if (Bounds.Width > 0) ApplyResponsiveLayout(Bounds.Width);
        if (_busy) return _refreshTask is { IsCompleted: false } refreshing ? refreshing : Task.CompletedTask;
        return _refreshTask = LoadAsync();
    }

    internal void Deactivate()
    {
        CancelMembershipLoad();
        DevicesExpander.IsExpanded = false;
        MembershipPlansExpander.IsExpanded = false;
        ClearPasswords();
        _registrationTimer?.Stop();
    }

    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested) return;
        if (_accounts is not null) _accounts.DeviceInvalidated -= OnDeviceInvalidated;
        UiText.LanguageChanged -= OnLanguageChanged;
        CancelMembershipLoad();
        _lifetime.Cancel();
        Deactivate();
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (_lifetime.IsCancellationRequested) return;
        PresentPlanBenefits();
        if (_status is { } status) Present(status);
        if (_memberStatus is { } member) PresentMembership(member);
        PresentLoginMode();
        PresentFeaturePlans();
        PresentMembershipState();
    });

    private void OnDeviceInvalidated(object? sender, AccountDeviceInvalidatedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            if (_lifetime.IsCancellationRequested) return;
            try
            {
                Present(await _accounts!.GetStatusAsync(cancellationToken: _lifetime.Token));
                SetAccountStatus(UiText.Localize(e.Message), isError: true);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        });

    private bool Register => ModeBox.SelectedIndex == 1;

    private async Task LoadAsync()
    {
        if (_accounts is null) return;
        SetBusy(true);
        try
        {
            var status = await _accounts.GetStatusAsync(true, _lifetime.Token);
            SetAccountStatus("");
            Present(status);
            await LoadMembershipAsync(sectionOnly: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            try { Present(await _accounts.GetStatusAsync(cancellationToken: _lifetime.Token)); }
            catch (Exception fallback) when (fallback is not OutOfMemoryException) { }
            var localized = UiText.Localize(exception.Message);
            SetAccountStatus(localized, isError: true);
            if (_status?.IsLoggedIn == true && _membership is not null && _memberStatus is null)
                MarkMembershipUnavailable(localized);
        }
        finally { SetBusy(false); }
    }

    private void Present(AccountStatus status)
    {
        if (_status?.User?.Id != status.User?.Id || _status?.Region != status.Region)
        {
            CancelMembershipLoad();
            _memberStatus = null;
            _membershipState = MembershipLoadState.Idle;
            _membershipError = "";
            TrialClaimButton.IsEnabled = false;
            TrialStatusText.IsVisible = false;
            ExpiryNoticeBorder.IsVisible = false;
            DeviceListPanel.Children.Clear();
            DeviceSlotsPanel.Children.Clear();
            DeviceCountText.Text = "";
            DeviceCapacityText.Text = "";
            SetMembershipMessage("");
            ClearPasswords();
            DevicesExpander.IsExpanded = false;
            MembershipPlansExpander.IsExpanded = false;
            ProfileExpander.IsExpanded = false;
            PasswordExpander.IsExpanded = false;
            AccountScrollViewer.ScrollToHome();
        }
        _status = status;
        if (status.IsLoggedIn) { _resetMode = false; ClearRegistration(); }
        if (status.User is null || status.User.EmailVerified) _emailCodeSent = false;
        _presenting = true;
        try { RegionBox.SelectedIndex = (int)status.Region; }
        finally { _presenting = false; }
        RestartText.IsVisible = status.RequiresDataRestart;
        AccountCard.IsVisible = status.IsLoggedIn;
        AccountPanel.IsVisible = status.IsLoggedIn;
        AccountSettingsCard.IsVisible = status.IsLoggedIn;
        SignInPanel.IsVisible = !status.IsLoggedIn;
        ApplyResetMode();
        SignOutButton.IsVisible = status.IsLoggedIn;
        MembershipRefreshButton.IsVisible = status.IsLoggedIn && _accounts is not null;
        MembershipPanel.IsVisible = status.IsLoggedIn && _membership is not null;
        UsernameText.Text = status.User?.Username;
        AccountRegionText.Text = UiText.Get(AccountRegions.DisplayName(status.Region));
        ProfileUsernameBox.Text = status.User?.Username ?? "";
        ProfileEmailBox.Text = status.User?.Email ?? "";
        PresentFeaturePlans();
        PresentMembershipState();
        if (status.IsLoggedIn) ClearPasswords();
        PresentEmailVerification();
        PublishAccountState();
    }

    private void ApplyResetMode()
    {
        var pending = _registration.Pending is not null;
        ResetPanel.IsVisible = _resetMode && !pending;
        RegistrationCodePanel.IsVisible = pending;
        SubmitButton.IsVisible = !_resetMode && !pending && _status?.IsLoggedIn != true;
        ForgotPasswordButton.IsVisible = !_resetMode && !pending && !Register;
        LoginIdentifierPanel.IsVisible = !pending;
        LoginPasswordPanel.IsVisible = !_resetMode && !pending;
        ConfirmPasswordPanel.IsVisible = !_resetMode && !pending && Register;
        RegistrationEmailPanel.IsVisible = !_resetMode && !pending && Register;
        ModeBox.IsEnabled = !_resetMode && !pending;
        if (pending) _registrationTimer?.Start();
        UpdateRegistrationCountdown();
    }

    private void PresentEmailVerification()
    {
        var user = _status?.User;
        var available = _status?.IsLoggedIn == true && user?.Email is not null;
        var verified = user?.EmailVerified == true;
        EmailVerifiedText.Text = available
            ? UiText.Get(verified ? "注册邮箱已验证。" : "注册邮箱尚未验证。验证后可找回密码。")
            : UiText.Get("此账号未设置注册邮箱，无法验证或找回密码。");
        SendEmailCodeButton.IsVisible = available && !verified && !_emailCodeSent;
        EmailCodePanel.IsVisible = available && !verified && _emailCodeSent;
    }

    private void SetBusy(bool value)
    {
        _busy = value;
        RegionPanel.IsEnabled = !value && _registration.Pending is null;
        SignInPanel.IsEnabled = !value;
        SubmitButton.IsEnabled = !value && !(Register && !_registrationAvailable);
        SignOutButton.IsEnabled = !value;
        AccountSettingsCard.IsEnabled = !value;
        LoadingIndicator.IsVisible = value;
        UpdateMembershipInteractiveState();
        UpdateRegistrationCountdown();
    }

    private void SetAccountStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.Classes.Set("accountStatusError", isError && !string.IsNullOrWhiteSpace(message));
    }

    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0) return;

        var narrowHeader = width < 640;
        Grid.SetRow(HeaderActionsPanel, narrowHeader ? 1 : 0);
        Grid.SetColumn(HeaderActionsPanel, narrowHeader ? 0 : 1);
        Grid.SetColumnSpan(HeaderActionsPanel, narrowHeader ? 2 : 1);
        HeaderActionsPanel.HorizontalAlignment = narrowHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        HeaderActionsPanel.Margin = narrowHeader ? new Thickness(0, 10, 0, 0) : default;

        var narrowCard = width < 600;
        Grid.SetRow(AccountCardActions, narrowCard ? 1 : 0);
        Grid.SetColumn(AccountCardActions, narrowCard ? 1 : 2);
        Grid.SetColumnSpan(AccountCardActions, narrowCard ? 2 : 1);
        AccountCardActions.HorizontalAlignment = narrowCard ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        TierBadgeBorder.HorizontalAlignment = narrowCard ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        MembershipExpiryText.TextAlignment = narrowCard ? TextAlignment.Left : TextAlignment.Right;
        Grid.SetRow(CloseAccountButton, narrowCard ? 1 : 0);
        Grid.SetColumn(CloseAccountButton, narrowCard ? 0 : 1);
        CloseAccountButton.HorizontalAlignment = narrowCard ? HorizontalAlignment.Left : HorizontalAlignment.Right;

        var narrowPlans = width < 720;
        PlanCardsGrid.ColumnDefinitions = new ColumnDefinitions(narrowPlans ? "*" : "*,*,*");
        Grid.SetRow(FreePlanCard, 0);
        Grid.SetColumn(FreePlanCard, 0);
        Grid.SetRow(TrialCard, narrowPlans ? 1 : 0);
        Grid.SetColumn(TrialCard, narrowPlans ? 0 : 1);
        Grid.SetRow(LifetimePlanCard, narrowPlans ? 2 : 0);
        Grid.SetColumn(LifetimePlanCard, narrowPlans ? 0 : 2);

        var narrowFields = width < 580;
        ProfileFieldsGrid.ColumnDefinitions = new ColumnDefinitions(narrowFields ? "*" : "*,*");
        Grid.SetRow(ProfileEmailFieldPanel, narrowFields ? 1 : 0);
        Grid.SetColumn(ProfileEmailFieldPanel, narrowFields ? 0 : 1);
        PasswordFieldsGrid.ColumnDefinitions = new ColumnDefinitions(narrowFields ? "*" : "*,*");
        Grid.SetRow(ConfirmNewPasswordFieldPanel, narrowFields ? 1 : 0);
        Grid.SetColumn(ConfirmNewPasswordFieldPanel, narrowFields ? 0 : 1);

        SignInPanel.Width = Math.Min(460, Math.Max(240, width - 76));
    }

    private async void OnRegionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_presenting || _busy || RegionPanel is null || _accounts is null || RegionBox.SelectedIndex < 0) return;
        CancelMembershipLoad();
        SetBusy(true);
        _resetMode = false;
        ClearRegistration();
        _emailCodeSent = false;
        ClearPasswords();
        UsernameBox.Text = "";
        RegistrationEmailBox.Text = "";
        SetAccountStatus("");
        try
        {
            Present(await _accounts.SelectRegionAsync((AccountRegion)RegionBox.SelectedIndex, _lifetime.Token));
            Present(await _accounts.GetStatusAsync(true, _lifetime.Token));
            await LoadMembershipAsync(sectionOnly: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private void OnModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ConfirmPasswordPanel is null || _busy) return;
        ClearRegistration();
        ConfirmPasswordPanel.IsVisible = Register;
        PresentLoginMode();
        ApplyResetMode();
        ClearPasswords();
        SetAccountStatus("");
    }

    private void PresentLoginMode()
    {
        SignInHeading.IsVisible = !Register;
        SignInSubtitle.IsVisible = !Register;
        RegisterHeading.IsVisible = Register;
        RegisterSubtitle.IsVisible = Register && _registrationAvailable;
        RegistrationNoticeBorder.IsVisible = Register && !_registrationAvailable;
        RegistrationNoticeText.Text = UiText.Get("注册暂未上线。当前版本无需注册即可免费使用全部功能。");
        RegisterSubtitle.Text = UiText.Get("创建账号后可主动领取一次 7 天试用，体验自备存储多端同步。");
        RegistrationEmailPanel.IsVisible = Register;
        LoginIdentifierLabel.Text = UiText.Get(Register ? "用户名" : "用户名或邮箱");
        UsernameHintText.Text = UiText.Get(Register ? "3–32 位字母、数字、点、下划线或连字符" : "使用用户名或邮箱登录同一个账号");
        UsernameBox.MaxLength = Register ? 32 : 254;
        SubmitButton.Content = UiText.Get(Register
            ? (_registrationAvailable ? "发送注册验证码" : "注册暂未上线")
            : "登录");
        SubmitButton.IsEnabled = !_busy && !(Register && !_registrationAvailable);
    }

    private async void OnSubmitClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        if (Register && !_registrationAvailable)
        {
            SetAccountStatus(UiText.Get("注册暂未上线。当前版本无需注册即可免费使用全部功能。"), isError: true);
            return;
        }
        if (Register && PasswordBox.Text != ConfirmPasswordBox.Text)
        { SetAccountStatus(UiText.Get("两次输入的密码不一致。"), isError: true); return; }
        SetBusy(true);
        SetAccountStatus(UiText.Get(Register ? "正在注册…" : "正在登录…"));
        try
        {
            if (Register)
            {
                var pending = await _accounts.BeginRegistrationAsync(_status?.ServerUrl ?? "", UsernameBox.Text ?? "",
                    PasswordBox.Text ?? "", RegistrationEmailBox.Text ?? "", ConfirmPasswordBox.Text ?? "", _lifetime.Token);
                BeginRegistrationVerification(pending);
                SetAccountStatus(UiText.Get("验证码已发送，验证邮箱后才会创建账号并登录。"));
                return;
            }
            Present(await _accounts.SignInAsync(_status?.ServerUrl ?? "", UsernameBox.Text ?? "", PasswordBox.Text ?? "", cancellationToken: _lifetime.Token));
            SetAccountStatus(UiText.Get("登录成功。"));
            await LoadMembershipAsync(sectionOnly: false);
            if (_status?.IsLoggedIn == true && _memberStatus is { } member)
                AccountSignedIn?.Invoke(this, new(_status, member.Membership));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { ClearPasswords(); SetBusy(false); }
    }

    private async void OnForgotPasswordClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null || Register) return;
        var identifier = (UsernameBox.Text ?? "").Trim();
        if (!AccountValidation.IsLogin(identifier))
        { SetAccountStatus(UiText.Get("请输入有效的用户名或邮箱。"), isError: true); return; }
        SetBusy(true);
        SetAccountStatus(UiText.Get("正在发送验证码…"));
        try
        {
            await _accounts.RequestPasswordResetAsync(_status?.ServerUrl ?? "", identifier, _lifetime.Token);
            _resetMode = true;
            ApplyResetMode();
            ResetCodeBox.Text = ""; ResetPasswordBox.Text = ""; ResetConfirmPasswordBox.Text = "";
            SetAccountStatus(UiText.Get("若该账号已绑定邮箱，验证码已发送（15 分钟内有效）。请查收邮件并设置新密码。"));
            ResetCodeBox.Focus();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private async void OnResetSubmitClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        if ((ResetPasswordBox.Text ?? "") != (ResetConfirmPasswordBox.Text ?? ""))
        { SetAccountStatus(UiText.Get("两次输入的密码不一致。"), isError: true); return; }
        SetBusy(true);
        SetAccountStatus(UiText.Get("正在重置密码…"));
        try
        {
            var user = await _accounts.ResetPasswordAsync(_status?.ServerUrl ?? "", UsernameBox.Text ?? "",
                ResetCodeBox.Text ?? "", ResetPasswordBox.Text ?? "", ResetConfirmPasswordBox.Text ?? "", _lifetime.Token);
            UsernameBox.Text = user.Username;
            _resetMode = false;
            ApplyResetMode();
            ClearPasswords();
            SetAccountStatus(UiText.Get("密码已重置，请使用新密码登录。"));
            PasswordBox.Focus();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private void OnResetCancelClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _resetMode = false;
        ApplyResetMode();
        ResetCodeBox.Text = ""; ResetPasswordBox.Text = ""; ResetConfirmPasswordBox.Text = "";
        SetAccountStatus(UiText.Get("已返回登录。"));
    }

    private async void OnSendEmailCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        SetBusy(true);
        SetAccountStatus(UiText.Get("正在发送邮箱验证码…"));
        try
        {
            await _accounts.RequestEmailVerificationAsync(_lifetime.Token);
            _emailCodeSent = true;
            EmailCodeBox.Text = "";
            PresentEmailVerification();
            EmailCodeBox.Focus();
            SetAccountStatus(UiText.Get("验证码已发送至注册邮箱（15 分钟内有效）。"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private async void OnConfirmEmailCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        SetBusy(true);
        SetAccountStatus(UiText.Get("正在验证邮箱…"));
        try
        {
            Present(await _accounts.ConfirmEmailVerificationAsync(EmailCodeBox.Text ?? "", _lifetime.Token));
            EmailCodeBox.Text = "";
            SetAccountStatus(UiText.Get("邮箱验证成功。"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private async void OnSignOutClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        CancelMembershipLoad();
        SetBusy(true);
        try
        {
            var revoked = await _accounts.SignOutAsync(_lifetime.Token);
            Present(await _accounts.GetStatusAsync(cancellationToken: _lifetime.Token));
            SetAccountStatus(UiText.Get(revoked ? "已退出登录。" : "已在本机退出；服务器暂时不可用，远端会话将在到期后失效。"), !revoked);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(exception.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private void ClearPasswords()
    {
        PasswordBox.Text = ""; ConfirmPasswordBox.Text = ""; ProfilePasswordBox.Text = "";
        CurrentPasswordBox.Text = ""; NewPasswordBox.Text = ""; ConfirmNewPasswordBox.Text = "";
        ResetCodeBox.Text = ""; ResetPasswordBox.Text = ""; ResetConfirmPasswordBox.Text = "";
    }

    private async void OnProfileSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        SetBusy(true);
        try
        {
            Present(await _accounts.UpdateProfileAsync(ProfileUsernameBox.Text ?? "", ProfilePasswordBox.Text ?? "", _lifetime.Token));
            SetAccountStatus(UiText.Get("账号资料已更新。"));
            ProfileExpander.IsExpanded = false;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(error.Message), isError: true);
        }
        finally { ClearPasswords(); SetBusy(false); }
    }

    private async void OnPasswordSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null) return;
        if (NewPasswordBox.Text != ConfirmNewPasswordBox.Text)
        { SetAccountStatus(UiText.Get("两次输入的密码不一致。"), isError: true); return; }
        SetBusy(true);
        try
        {
            Present(await _accounts.ChangePasswordAsync(CurrentPasswordBox.Text ?? "", NewPasswordBox.Text ?? "", _lifetime.Token));
            await LoadMembershipAsync(sectionOnly: false);
            PasswordExpander.IsExpanded = false;
            SetAccountStatus(UiText.Get("密码已修改，其他设备已退出登录。"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(error.Message), isError: true);
        }
        finally { ClearPasswords(); SetBusy(false); }
    }

    private async void OnCloseAccountClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _accounts is null || TopLevel.GetTopLevel(this) is not Window owner) return;
        var dialog = new AccountClosureWindow();
        if (!await dialog.ShowDialog<bool>(owner)) return;
        CancelMembershipLoad();
        SetBusy(true);
        try
        {
            await _accounts.CloseAccountAsync(dialog.CurrentPassword, "停用账号", _lifetime.Token);
            Present(await _accounts.GetStatusAsync(cancellationToken: _lifetime.Token));
            SetAccountStatus(UiText.Get("账号已注销，登录会话已撤销；必要的许可与审计记录、本地书库和自备存储数据保留。"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(error.Message), isError: true);
        }
        finally { dialog.ClearPassword(); ClearPasswords(); SetBusy(false); }
    }
}

internal sealed record AccountStateChangedEventArgs(AccountStatus Account, AccountMembership? Membership);
