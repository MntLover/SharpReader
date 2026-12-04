using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Libzora.Core;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace Libzora;

public partial class AccountCenterView
{
    private enum MembershipLoadState { Idle, Loading, Loaded, Unavailable, TimedOut }

    internal TimeSpan MembershipLoadTimeout { get; set; } = TimeSpan.FromSeconds(10);
    private MembershipLoadState _membershipState;
    private string _membershipError = "";
    private int _membershipGeneration;
    private CancellationTokenSource? _membershipCts;
    private bool _membershipLoading;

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

    private void MarkMembershipUnavailable(string message)
    {
        _membershipState = MembershipLoadState.Unavailable;
        _membershipError = message;
        PresentMembershipState();
    }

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
            if (_status?.User?.Id != status.Membership.AccountId || _status.Region != status.Membership.Region) return;
            _memberStatus = status;
            _membershipState = MembershipLoadState.Loaded;
            _membershipError = "";
            PresentMembership(status);
            PublishAccountState();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested || generation != _membershipGeneration) { }
        catch (OperationCanceledException)
        {
            _membershipState = MembershipLoadState.TimedOut;
            _membershipError = UiText.Get("读取会员信息超时，请重试。");
            if (_memberStatus is { } known && _status?.IsLoggedIn == true)
            {
                PresentMembership(known);
                PublishAccountState();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (_lifetime.IsCancellationRequested || generation != _membershipGeneration || _status?.IsLoggedIn != true) return;
            _membershipState = MembershipLoadState.Unavailable;
            _membershipError = UiText.Localize(error.Message);
            if (_memberStatus is { } known)
            {
                PresentMembership(known);
                PublishAccountState();
            }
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

    private void UpdateMembershipInteractiveState()
    {
        var interactive = !_busy && !_membershipLoading;
        MembershipPanel.IsEnabled = interactive;
        MembershipRefreshButton.IsEnabled = interactive && _accounts is not null;
        DevicesRetryButton.IsEnabled = interactive;
        DevicesPanelRetryButton.IsEnabled = interactive;
    }

    private void PresentMembership(DeviceFeatureStatus status)
    {
        var member = status.Membership;
        var tier = AccountVisuals.Tier(member);
        var now = DateTimeOffset.UtcNow;
        var expired = tier == "free" && member.FeatureExpiresAt is { } expiry && expiry <= now;
        var expiring = tier == "trial" && member.FeatureExpiresAt is { } reminderAt
            && MemberEntitlements.TrialRenewalReminder(reminderAt, now) is not null;
        SetMembershipAppearance(tier);
        TierBadgeText.Text = UiText.Get(MemberEntitlements.TierName(tier));
        MembershipSummary.Text = UiText.Get(tier switch
        {
            "trial" => "试用中 · 自备存储同步已解锁",
            "lifetime" => "永久买断 · 自备存储同步已解锁",
            _ => "Free · 畅享本地阅读"
        });
        MembershipHintText.Text = UiText.Get(tier is "trial" or "lifetime"
            ? "使用自己的 S3 / WebDAV，在多端同步书籍、阅读进度、书签和批注。"
            : "本地阅读、USB Kindle 同步、插件与自配 AI 接口永久免费。Free 不含多端同步。");
        MembershipExpiryText.Text = tier == "trial" && member.FeatureExpiresAt is { } until
            ? UiText.Get("试用至 {0:yyyy/MM/dd}", until.LocalDateTime)
            : UiText.Get(tier == "lifetime" ? "永久有效" : expired ? "试用已到期" : "永久免费");
        ExpiryNoticeBorder.IsVisible = expired || expiring;
        ExpiryNoticeText.Text = expired
            ? MemberEntitlements.TrialExpiryMessage(member.FeatureExpiresAt!.Value, now)
            : expiring ? MemberEntitlements.TrialRenewalMessage(member.FeatureExpiresAt!.Value, now) : "";
        PresentDevices(status);
        PresentMembershipState();
    }

    private void PresentMembershipState()
    {
        var failed = _membershipState is MembershipLoadState.Unavailable or MembershipLoadState.TimedOut;
        var timedOut = _membershipState == MembershipLoadState.TimedOut;

        if (_memberStatus is { } status)
        {
            var member = status.Membership;
            var remaining = Math.Max(0, member.DeviceLimit - member.LoggedInDeviceCount);
            var capacitySummary = remaining > 0
                ? UiText.Get("还可登录 {0} 台设备", remaining)
                : UiText.Get("设备名额已满");
            DevicesExpander.Header = UiText.Get("已登录设备 · {0} 台", member.LoggedInDeviceCount);
            DevicesExpander.Tag = failed
                ? UiText.Get(timedOut ? "设备信息读取超时" : "设备信息暂不可用")
                : UiText.Get("{0} / {1} 台 · {2}", member.LoggedInDeviceCount, member.DeviceLimit, capacitySummary);
            DevicesCapacityRow.IsVisible = true;
            DevicesErrorBanner.IsVisible = failed;
            DevicesErrorText.Text = _membershipError;
        }
        else
        {
            SetMembershipAppearance("free");
            TierBadgeText.Text = UiText.Get("已登录");
            MembershipExpiryText.Text = "";
            MembershipHintText.Text = "";
            MembershipSummary.Text = _membership is null
                ? UiText.Get("账户已登录")
                : _membershipState switch
                {
                    MembershipLoadState.TimedOut => UiText.Get("会员信息读取超时"),
                    MembershipLoadState.Unavailable => UiText.Get("会员信息暂不可用"),
                    _ => UiText.Get("正在读取会员信息…")
                };

            DevicesExpander.Header = DevicesTitleText.Text;
            DevicesExpander.Tag = _membershipState switch
            {
                MembershipLoadState.TimedOut => UiText.Get("设备信息读取超时"),
                MembershipLoadState.Unavailable => UiText.Get("设备信息暂不可用"),
                _ => UiText.Get("正在读取设备信息…")
            };
            DevicesCapacityRow.IsVisible = false;
            DeviceEmptyText.IsVisible = false;
            DevicesErrorBanner.IsVisible = failed;
            DevicesErrorText.Text = _membershipError;
        }

        DevicesRetryButton.IsVisible = failed;
        DevicesExpander.Classes.Set("statusWarning", failed);
        DevicesExpander.Classes.Set("hasInlineAction", failed);
    }

    private void SetMembershipAppearance(string tier)
    {
        foreach (var control in new Control[] { AvatarBorder, MembershipAvatarIcon, TierBadgeBorder, TierBadgeText })
            AccountVisuals.SetTier(control, tier);
        MembershipAvatarIcon.Data = AccountVisuals.MembershipIcon(tier);
    }

    private void PresentDevices(DeviceFeatureStatus status)
    {
        var member = status.Membership;
        DeviceCountText.Text = UiText.Get("{0} / {1} 台", member.LoggedInDeviceCount, member.DeviceLimit);
        var remaining = Math.Max(0, member.DeviceLimit - member.LoggedInDeviceCount);
        DeviceCapacityText.Text = UiText.Get(remaining > 0 ? "还可登录 {0} 台设备" : "设备名额已满，可退出旧设备后登录新设备。", remaining);
        DeviceSlotsPanel.Children.Clear();
        for (var index = 0; index < member.DeviceLimit; index++)
        {
            var slot = new Border { Width = 16, Height = 4, CornerRadius = new CornerRadius(2) };
            slot.Bind(Border.BackgroundProperty, this.GetResourceObservable(index < member.LoggedInDeviceCount ? "SuccessBrush" : "SoftHoverBrush"));
            DeviceSlotsPanel.Children.Add(slot);
        }
        DeviceListPanel.Children.Clear();
        var activeDevices = status.Devices.Where(item => item.State == "active")
            .OrderByDescending(item => item.DeviceId == status.CurrentDeviceId).ThenByDescending(item => item.LastSeenAt)
            .ToList();
        for (var index = 0; index < activeDevices.Count; index++)
        {
            var device = activeDevices[index];
            var current = device.DeviceId == status.CurrentDeviceId;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*,Auto,Auto"), ColumnSpacing = 12 };
            var icon = new ShapePath { Data = AccountVisuals.DeviceIcon(device.Platform), Width = 18, Height = 18, Classes = { "accountDeviceIcon" } };
            icon.Classes.Set("current", current);
            var avatar = new Border { Width = 36, Height = 36, Child = icon, Classes = { "accountDeviceAvatar" } };
            avatar.Classes.Set("current", current);
            row.Children.Add(avatar);
            var description = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = device.Name, FontSize = 13, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(name, device.Name);
            description.Children.Add(name);
            if (current)
            {
                var badge = new TextBlock { Text = UiText.Get("当前设备"), FontSize = 10 };
                badge.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("SuccessBrush"));
                var badgeBorder = new Border
                {
                    Child = badge, Padding = new Thickness(6, 2),
                    VerticalAlignment = VerticalAlignment.Center
                };
                badgeBorder.Bind(Border.BackgroundProperty, this.GetResourceObservable("AccountSuccessTintBrush"));
                Grid.SetColumn(badgeBorder, 2);
                row.Children.Add(badgeBorder);
            }
            var activity = new TextBlock { Text = UiText.Get("{0} · 最近活跃 {1}", device.Platform, LastActivity(device.LastSeenAt)), Classes = { "accountMuted" }, FontSize = 11 };
            ToolTip.SetTip(activity, device.LastSeenAt.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss", UiText.CurrentCulture));
            description.Children.Add(activity);
            Grid.SetColumn(description, 1);
            row.Children.Add(description);
            var button = new Button
            {
                Content = UiText.Get(current ? "退出此设备" : "退出设备"), Tag = device.DeviceId,
                VerticalAlignment = VerticalAlignment.Center, Classes = { "accountTextAction" }
            };
            Avalonia.Automation.AutomationProperties.SetName(button, UiText.Get("退出设备 {0}", device.Name));
            button.Click += OnKickDeviceClick;
            Grid.SetColumn(button, 3);
            row.Children.Add(button);
            var wrapper = new Border { Child = row, Classes = { "flatRow", "accountDeviceRow" } };
            if (index == activeDevices.Count - 1) wrapper.Classes.Add("last");
            DeviceListPanel.Children.Add(wrapper);
        }
        DeviceEmptyText.IsVisible = DeviceListPanel.Children.Count == 0;
    }

    private void PresentAccountSubtitles()
    {
        AccountPageSubtitle.Text = UiText.Get(_registrationAvailable
            ? "管理账号、设备与自备存储同步权益"
            : "账号注册暂未上线，当前版本全部功能免费使用。");
        RegisterSubtitle.Text = UiText.Get("创建账号后可主动领取一次 7 天试用，体验自备存储多端同步。");
    }

    private void PublishAccountState()
    {
        if (_status is { } status) AccountStateChanged?.Invoke(this, new(status, _memberStatus?.Membership));
    }

    private static string LastActivity(DateTimeOffset seen)
    {
        var elapsed = DateTimeOffset.UtcNow - seen;
        return elapsed.TotalMinutes < 1 ? UiText.Get("刚刚") : elapsed.TotalHours < 1 ? UiText.Get("{0} 分钟前", (int)elapsed.TotalMinutes)
            : elapsed.TotalDays < 1 ? UiText.Get("{0} 小时前", (int)elapsed.TotalHours) : elapsed.TotalDays < 7
                ? UiText.Get("{0} 天前", (int)elapsed.TotalDays) : seen.LocalDateTime.ToString("MM/dd HH:mm", UiText.CurrentCulture);
    }

    private async void OnMembershipRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _membershipLoading) return;
        await RefreshAsync();
    }

    private async void OnMembershipRetryClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _membershipLoading) return;
        await LoadMembershipAsync(sectionOnly: true);
    }

    private async void OnKickDeviceClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _membershipLoading || _membership is null || sender is not Button { Tag: Guid device }) return;
        CancelMembershipLoad();
        SetBusy(true);
        try
        {
            await _membership.KickAsync(device, _lifetime.Token);
            Present(await _accounts!.GetStatusAsync(cancellationToken: _lifetime.Token));
            await LoadMembershipAsync(sectionOnly: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetAccountStatus(UiText.Localize(error.Message), isError: true);
        }
        finally { SetBusy(false); }
    }
}
