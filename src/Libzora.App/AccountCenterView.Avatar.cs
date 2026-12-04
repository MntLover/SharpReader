using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

public partial class AccountCenterView
{
    private const int AvatarGridColumns = 4;

    private AccountAvatarStore? _avatarStore;
    private AccountRegion? _avatarRegion;
    private Guid? _avatarUserId;
    private string? _selectedAvatarId;
    private int _avatarLoadGeneration;
    private Task _avatarOperation = Task.CompletedTask;

    private Flyout? _avatarPickerFlyout;
    private Border? _avatarPickerPanel;
    private TextBlock? _avatarPickerTitle;
    private TextBlock? _avatarPickerSubtitle;
    private Button? _avatarResetButton;
    private Button? _avatarCloseButton;
    private readonly List<(string Id, Button Button, TextBlock Label)> _avatarOptionItems = [];
    private bool _restoreAvatarFocusOnClose;

    internal Flyout? AvatarPickerFlyout => _avatarPickerFlyout;
    internal string? SelectedAvatarId => _selectedAvatarId;
    internal Task PendingAvatarOperation => _avatarOperation;

    private void SyncAvatarForAccount(AccountStatus status)
    {
        if (!status.IsLoggedIn || status.User is not { Id: var userId } || userId == Guid.Empty)
        {
            _avatarLoadGeneration++;
            CloseAvatarPicker();
            _avatarRegion = null;
            _avatarUserId = null;
            _selectedAvatarId = null;
            ApplyAvatarVisual();
            return;
        }

        if (_avatarRegion == status.Region && _avatarUserId == userId)
        {
            ApplyAvatarVisual();
            return;
        }

        CloseAvatarPicker();
        _avatarRegion = status.Region;
        _avatarUserId = userId;
        _selectedAvatarId = null;
        ApplyAvatarVisual();

        var generation = ++_avatarLoadGeneration;
        _avatarOperation = LoadUserAvatarAsync(status.Region, userId, generation);
    }

    private async Task LoadUserAvatarAsync(AccountRegion region, Guid userId, int generation)
    {
        if (_avatarStore is null) return;
        try
        {
            var loaded = AccountAvatarCatalog.NormalizeId(
                await _avatarStore.LoadAvatarIdAsync(region, userId, _lifetime.Token));
            if (_lifetime.IsCancellationRequested || generation != _avatarLoadGeneration
                || _avatarRegion != region || _avatarUserId != userId)
            {
                return;
            }

            _selectedAvatarId = loaded;
            ApplyAvatarVisual();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SoftwareLog.ErrorWithoutMessage("account.avatar.load", error);
        }
    }

    private async Task AwaitAvatarOperationSafeAsync()
    {
        try { await _avatarOperation; }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    private void ApplyAvatarVisual()
    {
        var hasCustom = AccountAvatarCatalog.TryGet(_selectedAvatarId, out var active);
        MembershipAvatarIcon.IsVisible = !hasCustom;
        SelectedAvatarArtwork.IsVisible = hasCustom;
        SelectedAvatarArtwork.AvatarId = hasCustom ? active.Id : null;
        UpdateAvatarPickerSelectionState();
    }

    private void UpdateAvatarPickerSelectionState()
    {
        var normalized = AccountAvatarCatalog.NormalizeId(_selectedAvatarId);
        foreach (var (id, button, _) in _avatarOptionItems)
            button.Classes.Set("selected", string.Equals(id, normalized, StringComparison.Ordinal));
        if (_avatarResetButton is not null)
            _avatarResetButton.IsEnabled = normalized is not null;
    }

    private void OnAvatarPickerClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _status?.IsLoggedIn != true || _status.User is not { Id: var userId } || userId == Guid.Empty)
            return;

        EnsureAvatarPickerFlyout();
        if (_avatarPickerFlyout!.IsOpen)
        {
            CloseAvatarPicker(restoreFocus: true);
            return;
        }

        RefreshAvatarPickerLocalization();
        UpdateAvatarPickerSelectionState();
        _avatarPickerFlyout.ShowAt(AvatarPickerButton);
    }

    private void EnsureAvatarPickerFlyout()
    {
        if (_avatarPickerFlyout is not null) return;

        _avatarPickerTitle = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Text = UiText.Get("选择头像")
        };
        _avatarPickerTitle.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("InkBrush"));

        _avatarPickerSubtitle = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Text = UiText.Get("12 种内置树木头像，仅保存在本机")
        };
        _avatarPickerSubtitle.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("MutedInkBrush"));

        var header = new StackPanel
        {
            Spacing = 2,
            Children = { _avatarPickerTitle, _avatarPickerSubtitle }
        };

        var grid = new UniformGrid
        {
            Name = "AvatarOptionsGrid",
            Columns = AvatarGridColumns,
            Margin = new Thickness(0, 10, 0, 10)
        };

        _avatarOptionItems.Clear();
        foreach (var def in AccountAvatarCatalog.All)
        {
            var thumbBorder = new Border
            {
                Width = 44,
                Height = 44,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = new AccountTreeAvatarView
                {
                    AvatarId = def.Id,
                    Width = 42,
                    Height = 42,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            thumbBorder.Bind(Border.BorderBrushProperty, this.GetResourceObservable("HairlineBrush"));

            var label = new TextBlock
            {
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Text = UiText.Get(def.LabelSource)
            };
            label.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("InkBrush"));

            var optionButton = new Button
            {
                Name = $"AvatarOption_{def.Id}",
                Tag = def.Id,
                Margin = new Thickness(3),
                Classes = { "avatarOptionButton" },
                Content = new StackPanel
                {
                    Spacing = 5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { thumbBorder, label }
                }
            };
            AutomationProperties.SetName(optionButton, UiText.Get(def.LabelSource));
            optionButton.Click += (_, _) => _ = SelectAvatarAsync(def.Id);
            grid.Children.Add(optionButton);
            _avatarOptionItems.Add((def.Id, optionButton, label));
        }

        _avatarResetButton = new Button
        {
            Name = "AvatarResetButton",
            Content = UiText.Get("恢复默认"),
            Classes = { "accountAvatarFooterAction" },
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(_avatarResetButton, UiText.Get("恢复默认"));
        _avatarResetButton.Click += (_, _) => _ = SelectAvatarAsync(null);

        _avatarCloseButton = new Button
        {
            Name = "AvatarCloseButton",
            Content = UiText.Get("关闭"),
            Classes = { "accountAvatarFooterAction" },
            HorizontalAlignment = HorizontalAlignment.Right
        };
        AutomationProperties.SetName(_avatarCloseButton, UiText.Get("关闭"));
        _avatarCloseButton.Click += (_, _) => CloseAvatarPicker(restoreFocus: true);

        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        footerGrid.Children.Add(_avatarResetButton);
        Grid.SetColumn(_avatarCloseButton, 1);
        footerGrid.Children.Add(_avatarCloseButton);

        var footerBorder = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
            Child = footerGrid
        };
        footerBorder.Bind(Border.BorderBrushProperty, this.GetResourceObservable("HairlineBrush"));

        _avatarPickerPanel = new Border
        {
            Name = "AvatarPickerPanel",
            Width = 336,
            Padding = new Thickness(14, 12),
            Child = new StackPanel
            {
                Spacing = 0,
                Children = { header, grid, footerBorder }
            }
        };
        _avatarPickerPanel.KeyDown += OnAvatarPickerPanelKeyDown;

        _avatarPickerFlyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            VerticalOffset = 18,
            ShowMode = FlyoutShowMode.Standard,
            FlyoutPresenterClasses = { "accountAvatarFlyout" },
            Content = _avatarPickerPanel
        };
        _avatarPickerFlyout.Opened += OnAvatarPickerFlyoutOpened;
        _avatarPickerFlyout.Closed += OnAvatarPickerFlyoutClosed;
    }

    private void OnAvatarPickerFlyoutOpened(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_lifetime.IsCancellationRequested || _avatarPickerFlyout?.IsOpen != true) return;
            var target = _avatarOptionItems
                .FirstOrDefault(item => string.Equals(item.Id, _selectedAvatarId, StringComparison.Ordinal))
                .Button ?? _avatarOptionItems.FirstOrDefault().Button;
            target?.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnAvatarPickerFlyoutClosed(object? sender, EventArgs e)
    {
        if (!_restoreAvatarFocusOnClose) return;
        _restoreAvatarFocusOnClose = false;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_lifetime.IsCancellationRequested && AvatarPickerButton.IsEffectivelyVisible)
                AvatarPickerButton.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnAvatarPickerPanelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseAvatarPicker(restoreFocus: true);
            return;
        }

        if (_avatarOptionItems.Count == 0) return;

        var delta = e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -AvatarGridColumns,
            Key.Down => AvatarGridColumns,
            _ => 0
        };
        if (delta == 0) return;

        var topLevel = TopLevel.GetTopLevel(_avatarPickerPanel);
        var focused = topLevel?.FocusManager?.GetFocusedElement() as Control;
        var currentIndex = _avatarOptionItems.FindIndex(item => ReferenceEquals(item.Button, focused));
        if (currentIndex < 0) return;

        var nextIndex = currentIndex + delta;
        if (nextIndex >= 0 && nextIndex < _avatarOptionItems.Count)
        {
            _avatarOptionItems[nextIndex].Button.Focus();
            e.Handled = true;
        }
    }

    private void CloseAvatarPicker(bool restoreFocus = false)
    {
        if (_avatarPickerFlyout?.IsOpen != true) return;
        _restoreAvatarFocusOnClose = restoreFocus;
        _avatarPickerFlyout.Hide();
    }

    private void RefreshAvatarPickerLocalization()
    {
        if (_avatarPickerTitle is not null)
            _avatarPickerTitle.Text = UiText.Get("选择头像");
        if (_avatarPickerSubtitle is not null)
            _avatarPickerSubtitle.Text = UiText.Get("12 种内置树木头像，仅保存在本机");
        if (_avatarResetButton is not null)
        {
            var resetText = UiText.Get("恢复默认");
            _avatarResetButton.Content = resetText;
            AutomationProperties.SetName(_avatarResetButton, resetText);
        }
        if (_avatarCloseButton is not null)
        {
            var closeText = UiText.Get("关闭");
            _avatarCloseButton.Content = closeText;
            AutomationProperties.SetName(_avatarCloseButton, closeText);
        }

        foreach (var (id, button, label) in _avatarOptionItems)
        {
            if (!AccountAvatarCatalog.TryGet(id, out var def)) continue;
            var localized = UiText.Get(def.LabelSource);
            label.Text = localized;
            AutomationProperties.SetName(button, localized);
        }
    }

    private async Task SelectAvatarAsync(string? avatarId)
    {
        if (_busy || _status?.IsLoggedIn != true || _status.User is not { Id: var userId } || userId == Guid.Empty)
            return;

        var normalized = AccountAvatarCatalog.NormalizeId(avatarId);
        var region = _status.Region;
        _avatarLoadGeneration++;
        _avatarRegion = region;
        _avatarUserId = userId;
        _selectedAvatarId = normalized;
        ApplyAvatarVisual();
        CloseAvatarPicker(restoreFocus: true);

        if (_avatarStore is null) return;
        var saveTask = PersistAvatarSelectionAsync(region, userId, normalized);
        _avatarOperation = saveTask;
        await saveTask;
    }

    private async Task PersistAvatarSelectionAsync(AccountRegion region, Guid userId, string? normalized)
    {
        try
        {
            await _avatarStore!.SaveAvatarIdAsync(region, userId, normalized, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SoftwareLog.ErrorWithoutMessage("account.avatar.save", error);
            SetAccountStatus(UiText.Localize(error.Message), isError: true);
        }
    }
}
