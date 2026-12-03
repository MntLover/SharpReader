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
        SetMembershipMessage(message, isError: true);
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
        if (_memberStatus is not null) SetMembershipMessage("");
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
            SetMembershipMessage("");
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
            SetMembershipMessage(_membershipError, isError: true);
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
            SetMembershipMessage(_membershipError, isError: true);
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
        MembershipRetryButton.IsEnabled = interactive;
        MembershipPanelRetryButton.IsEnabled = interactive;
        TrialClaimButton.IsEnabled = false;
        if (_memberStatus is { } status) PresentTrial(status.Membership);
        PresentFeaturePlans();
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
        PresentTrial(member);
        PresentFeaturePlans();
        PresentMembershipState();
    }

    private void PresentMembershipState()
    {
        var failed = _membershipState is MembershipLoadState.Unavailable or MembershipLoadState.TimedOut;
        var timedOut = _membershipState == MembershipLoadState.TimedOut;

        if (_memberStatus is { } status)
        {
            var member = status.Membership;
            var tier = AccountVisuals.Tier(member);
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

            var planSummary = FormatPlanSummary(tier, member.FeatureExpiresAt);
            MembershipPlansExpander.Header = $"{PlansTitleText.Text} · {PlansRegionText.Text} · {planSummary}";
            MembershipPlansExpander.Tag = failed
                ? UiText.Get(timedOut ? "会员信息读取超时" : "会员信息暂不可用")
                : MembershipExpiryText.Text;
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

            MembershipPlansExpander.Header = $"{PlansTitleText.Text} · {PlansRegionText.Text}";
            MembershipPlansExpander.Tag = _membershipState switch
            {
                MembershipLoadState.TimedOut => UiText.Get("会员信息读取超时"),
                MembershipLoadState.Unavailable => UiText.Get("会员信息暂不可用"),
                _ => UiText.Get("正在读取会员信息…")
            };
        }

        DevicesRetryButton.IsVisible = failed;
        DevicesExpander.Classes.Set("statusWarning", failed);
        DevicesExpander.Classes.Set("hasInlineAction", failed);

        MembershipRetryButton.IsVisible = failed;
        MembershipPanelRetryButton.IsVisible = failed;
        MembershipPlansExpander.Classes.Set("statusWarning", failed);
        MembershipPlansExpander.Classes.Set("hasInlineAction", failed);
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

    private void PresentTrial(AccountMembership member)
    {
        var tier = AccountVisuals.Tier(member);
        var active = tier == "trial";
        TrialClaimButton.IsEnabled = !_busy && !_membershipLoading && member.TrialAvailable && !member.TrialClaimed && tier == "free";
        TrialClaimButton.Content = UiText.Get(active ? "试用中" : tier == "lifetime" ? "已永久买断"
            : member.TrialClaimed ? "已领取过试用" : member.TrialAvailable ? "领取 7 天试用" : "暂不可领取");
        TrialStatusText.IsVisible = active || member.TrialClaimed;
        TrialStatusText.Text = active && member.FeatureExpiresAt is { } until
            ? UiText.Get("试用期至 {0:yyyy/MM/dd}，可购买永久买断继续使用。", until.LocalDateTime)
            : member.TrialClaimed ? UiText.Get("每个账号仅可主动领取一次。") : "";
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

    private void PresentPlanBenefits()
    {
        AccountPageSubtitle.Text = UiText.Get(_registrationAvailable
            ? "管理账号、设备与自备存储同步权益"
            : "账号注册暂未上线，当前版本全部功能免费使用。");
        SignInSubtitle.Text = UiText.Get("登录后管理账号与最多 6 台设备，按需领取试用或购买永久买断。");
        RegisterSubtitle.Text = UiText.Get("创建账号后可主动领取一次 7 天试用，体验自备存储多端同步。");
        PlansSubtitleText.Text = UiText.Get("Free 免费本地阅读；7 天试用与永久买断享有相同的自备存储同步功能。");
        FreeTaglineText.Text = UiText.Get("永久免费本地阅读");
        FreeFooterText.Text = UiText.Get("本地书库与自配 AI 接口免费使用，不含多端同步。");
        TrialTitleText.Text = UiText.Get("7 天试用");
        TrialTaglineText.Text = UiText.Get("完整体验买断功能");
        TrialPeriodText.Text = UiText.Get("每账号主动领取一次，连续 7 天");
        TrialFooterText.Text = UiText.Get("到期不删除本地或自备存储数据，购买买断后可继续同步。");
        LifetimeNameText.Text = UiText.Get("永久买断");
        LifetimeTaglineText.Text = UiText.Get("一次购买，永久使用");
        LifetimePeriodText.Text = UiText.Get("一次付费，永久有效");
        LifetimeFooterText.Text = UiText.Get("存储服务由你自行配置和管理，试用与买断同步功能相同。");
        Benefits(FreeBenefitsPanel, ["本地书库管理与阅读", "USB Kindle 书籍与批注双向同步", "插件功能", "自配 AI 接口", "加密备份"]);
        string[] syncBenefits = ["包含全部 Free 权益", "自备 S3 / WebDAV 多端同步", "多端进度、书签、批注和书籍同步", "最多 6 台设备登录"];
        Benefits(TrialBenefitsPanel, syncBenefits);
        Benefits(LifetimeBenefitsPanel, syncBenefits);
    }

    private void Benefits(StackPanel panel, string[] benefits)
    {
        panel.Children.Clear();
        foreach (var benefit in benefits)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("14,8,*") };
            var check = new ShapePath { Classes = { "accountBenefitCheck" } };
            check.Bind(ShapePath.DataProperty, this.GetResourceObservable("AccountCheckGeometry"));
            row.Children.Add(check);
            var text = new TextBlock { Text = UiText.Get(benefit), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            Grid.SetColumn(text, 2);
            row.Children.Add(text);
            panel.Children.Add(row);
        }
    }

    private void PresentFeaturePlans()
    {
        var tier = _memberStatus is null ? "" : AccountVisuals.Tier(_memberStatus.Membership);
        var hasLifetime = tier == "lifetime";
        FreePlanCard.Classes.Set("current", tier == "free");
        TrialCard.Classes.Set("current", tier == "trial");
        LifetimePlanCard.Classes.Set("current", hasLifetime);
        FreePlanButton.Content = UiText.Get(tier == "free" ? "当前方案" : "永久免费");
        LifetimePriceText.Text = "¥88";
        LifetimeRightsButton.IsEnabled = !_busy && !_membershipLoading && !hasLifetime
            && _membership is not null && _status?.IsLoggedIn == true;
        LifetimeRightsButton.Content = UiText.Get(hasLifetime ? "已永久买断" : "刷新权益");
        PlanEntitlementHintText.Text = UiText.Get("买断权益直接绑定账号，开通后刷新即可使用。服务端仅验证功能权益，不处理支付或订单。");
        PlansRegionText.Text = UiText.Get(AccountRegions.DisplayName(_status?.Region ?? AccountRegion.International));
        if (_memberStatus is { } status) PresentTrial(status.Membership);
    }

    private void PublishAccountState()
    {
        if (_status is { } status) AccountStateChanged?.Invoke(this, new(status, _memberStatus?.Membership));
    }

    private void SetMembershipMessage(string message, bool isError = false)
    {
        var hasMessage = !string.IsNullOrWhiteSpace(message);
        MembershipStatus.Text = message;
        MembershipStatus.IsVisible = hasMessage;
        MembershipStatusBanner.IsVisible = hasMessage;
        MembershipStatusBanner.Classes.Set("info", !isError);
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
            SetMembershipMessage(UiText.Localize(error.Message), isError: true);
        }
        finally { SetBusy(false); }
    }

    private async void OnTrialClaimClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _membershipLoading || _membership is null || _status?.IsLoggedIn != true
            || _memberStatus is not { Membership: { TrialAvailable: true, TrialClaimed: false } member }
            || AccountVisuals.Tier(member) != "free") return;
        CancelMembershipLoad();
        SetBusy(true);
        SetMembershipMessage(UiText.Get("正在领取 7 天免费试用…"));
        try
        {
            var claimed = await _membership.ClaimTrialAsync(_lifetime.Token);
            if (_status?.User?.Id != claimed.AccountId || _status.Region != claimed.Region) return;
            if (_memberStatus is { } known)
            {
                _memberStatus = known with { Membership = claimed };
                PresentMembership(_memberStatus);
                PublishAccountState();
            }
            await LoadMembershipAsync(sectionOnly: false);
            SetMembershipMessage(UiText.Get("7 天试用已开通，可使用自备 S3 / WebDAV 同步书籍、阅读进度、书签和批注。"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetMembershipMessage(UiText.Localize(error.Message), isError: true);
        }
        finally { SetBusy(false); }
    }
}
