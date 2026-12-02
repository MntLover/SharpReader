using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Series stack interactions shared by the computer and device shelves.
/// </summary>
public partial class MainWindow
{
    private const double SeriesTileWidth = 140d;
    private const double SeriesTileSpacing = 14d;
    private const double SeriesTilePitch = SeriesTileWidth + SeriesTileSpacing;

    private BookCardViewModel? _seriesShelfActiveStack;
    private readonly HashSet<BookCardViewModel> _seriesShelfHeldCards = [];
    private readonly List<Action> _seriesShelfCleanupActions = [];
    private int _seriesShelfTileCount;
    private int? _seriesShelfPendingCenterIndex;
    private int _seriesShelfTransitionVersion;

    private bool IsSeriesOverlayHoldingCard(BookCardViewModel card) =>
        SeriesShelfOverlay.IsVisible && _seriesShelfHeldCards.Contains(card);

    private void BookSeriesBadge_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: BookCardViewModel card } || !card.IsSeriesStack)
            return;
        ShowLocalSeriesOverlay(card);
        e.Handled = true;
    }

    private MenuItem BuildLocalSeriesMenu(BookCardViewModel card) =>
        CreateMenuItem(
            T("展开系列：{0}", card.SeriesTitle ?? card.SeriesCountLabel),
            () =>
            {
                ShowLocalSeriesOverlay(card);
                return Task.CompletedTask;
            });

    private void ShowLocalSeriesOverlay(BookCardViewModel stack)
    {
        if (LibraryDetailPane.IsVisible)
            ClearSelectedBook();

        ResetSeriesShelfSession();
        _seriesShelfActiveStack = stack;
        _seriesShelfHeldCards.Add(stack);
        foreach (var member in stack.SeriesMembers)
            _seriesShelfHeldCards.Add(member);

        var orderedMembers = OrderLocalSeriesMembers(stack);
        _seriesShelfOrderedVolumes = orderedMembers;
        _seriesShelfCurrentFront = stack;
        _seriesShelfFocusedVolume = null;
        if (SeriesShelfSelectButton is not null)
            SeriesShelfSelectButton.IsVisible = true;
        if (SeriesShelfActionsButton is not null)
            SeriesShelfActionsButton.IsVisible = true;

        var tiles = orderedMembers.Select(member =>
        {
            var volume = member;
            volume.LoadCover();
            if (volume.CoverImage is null
                && volume.Book.Files.Any(file => string.Equals(file.Format, "pdf", StringComparison.OrdinalIgnoreCase)))
            {
                _ = RestoreVisiblePdfCoverAsync(volume);
            }

            var currentLabel = volume.Book.ReadingStatus == LibraryReadingStatus.Reading
                ? T("阅读中")
                : T("当前封面");
            var finishedBadgeLabel = volume.Book.ReadingStatus == LibraryReadingStatus.Finished
                ? T("✓ 已读")
                : volume.Book.ReadingStatus == LibraryReadingStatus.Reading
                    ? T("阅读中")
                    : null;

            return BuildSeriesVolumeTile(
                title: SeriesVolumeLabel(volume.Book.SeriesIndex, volume.Title),
                authors: volume.Authors,
                formatLabel: volume.FormatLabel,
                getCover: () => volume.CoverImage,
                coverNotifier: volume,
                coverPropertyName: nameof(BookCardViewModel.CoverImage),
                readActionLabel: T("阅读"),
                currentLabel: currentLabel,
                readingBadgeLabel: finishedBadgeLabel,
                isSelected: () => !_seriesShelfMultiSelectMode && ReferenceEquals(_seriesShelfFocusedVolume, volume),
                isCurrent: () => ReferenceEquals(_seriesShelfCurrentFront, volume),
                isMultiSelected: () => IsSeriesShelfVolumeMultiSelected(volume),
                registerStateUpdater: updater => _seriesShelfStateUpdaters.Add((volume, updater)),
                statusBadges: BuildLocalVolumeStatusBadges(volume),
                onActivate: async () =>
                {
                    if (_seriesShelfMultiSelectMode || _seriesShelfLastPointerHadCtrl)
                    {
                        _seriesShelfLastPointerHadCtrl = false;
                        ToggleSeriesShelfVolumeSelection(volume);
                        return;
                    }

                    if (ReferenceEquals(_seriesShelfFocusedVolume, volume))
                    {
                        CloseSeriesShelfOverlay(immediate: true);
                        await OpenBookAsync(volume);
                        return;
                    }

                    _seriesShelfFocusedVolume = volume;
                    _seriesShelfCurrentFront = volume;
                    SyncAllSeriesShelfTileStates();
                    var activeStack = _seriesShelfActiveStack ?? stack;
                    PromoteLocalSeriesVolume(activeStack, volume);
                    if (ViewModel.ShelfBooks.Contains(volume))
                        _seriesShelfActiveStack = volume;
                },
                onOpenReader: async () =>
                {
                    if (_seriesShelfMultiSelectMode)
                    {
                        ToggleSeriesShelfVolumeSelection(volume);
                        return;
                    }
                    CloseSeriesShelfOverlay(immediate: true);
                    await OpenBookAsync(volume);
                },
                onContextRequested: (target, _) =>
                {
                    var activeStack = _seriesShelfActiveStack ?? stack;
                    var menu = BuildExpandedSeriesVolumeContextMenu(activeStack, volume);
                    OpenBookContextMenu(menu, target);
                });
        });

        var centerIndex = 0;
        for (var i = 0; i < orderedMembers.Count; i++)
        {
            if (ReferenceEquals(orderedMembers[i], _seriesShelfCurrentFront))
            {
                centerIndex = i;
                break;
            }
        }

        var finishedCount = orderedMembers.Count(member => member.Book.ReadingStatus == LibraryReadingStatus.Finished);
        var countLabel = finishedCount > 0
            ? T("{0} 册 · 已读 {1}/{0}", orderedMembers.Count, finishedCount)
            : stack.SeriesCountLabel;

        ShowSeriesShelfOverlay(
            stack.SeriesTitle ?? stack.DisplayTitle,
            countLabel,
            tiles,
            centerIndex,
            orderedMembers.Count);
    }

    private void PromoteLocalSeriesVolume(BookCardViewModel stack, BookCardViewModel member)
    {
        ViewModel.PromoteSeriesVolume(stack, member);
        var promoted = ViewModel.ShelfBooks.FirstOrDefault(card => ReferenceEquals(card, member));
        if (promoted is null) return;

        _selectedBookIds.Clear();
        _selectedBookIds.Add(promoted.Book.Id);
        _selectedCard = promoted;
        _multiSelectAnchor = promoted;
        UpdateMultiSelectionUi();
    }

    private void DeviceSeriesBadge_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: KindleBookCardViewModel card } || !card.IsSeriesStack)
            return;
        ShowDeviceSeriesOverlay(card);
        e.Handled = true;
    }

    private MenuItem BuildDeviceSeriesMenu(KindleBookCardViewModel card) =>
        CreateMenuItem(
            T("展开系列：{0}", card.SeriesTitle ?? card.SeriesCountLabel),
            () =>
            {
                ShowDeviceSeriesOverlay(card);
                return Task.CompletedTask;
            });

    private void ShowDeviceSeriesOverlay(KindleBookCardViewModel stack)
    {
        ResetSeriesShelfSession();
        if (SeriesShelfSelectButton is not null)
            SeriesShelfSelectButton.IsVisible = false;
        if (SeriesShelfActionsButton is not null)
            SeriesShelfActionsButton.IsVisible = false;
        var orderedMembers = OrderDeviceSeriesMembers(stack);
        var centerIndex = 0;
        for (var i = 0; i < orderedMembers.Count; i++)
        {
            if (ReferenceEquals(orderedMembers[i], stack))
            {
                centerIndex = i;
                break;
            }
        }

        var tiles = orderedMembers.Select(member =>
        {
            var volume = member;
            var isCurrent = ReferenceEquals(volume, stack);
            return BuildSeriesVolumeTile(
                title: SeriesVolumeLabel(null, volume.Title),
                authors: volume.Authors,
                formatLabel: volume.FormatLabel,
                getCover: () => volume.CoverImage,
                coverNotifier: volume,
                coverPropertyName: nameof(KindleBookCardViewModel.CoverImage),
                readActionLabel: null,
                currentLabel: T("当前封面"),
                readingBadgeLabel: null,
                isSelected: () => false,
                isCurrent: () => isCurrent,
                isMultiSelected: () => false,
                registerStateUpdater: null,
                statusBadges: BuildDeviceVolumeStatusBadges(volume),
                onActivate: async () =>
                {
                    CloseSeriesShelfOverlay();
                    await PromoteDeviceSeriesVolume(stack: stack, member: volume);
                },
                onOpenReader: null,
                onContextRequested: (target, _) =>
                    ShowDeviceSingleBookContextMenu(target, volume));
        });

        ShowSeriesShelfOverlay(
            stack.SeriesTitle ?? stack.DisplayTitle,
            stack.SeriesCountLabel,
            tiles,
            centerIndex,
            orderedMembers.Count);
    }

    private void ShowSeriesShelfOverlay(
        string title,
        string countLabel,
        IEnumerable<Control> tiles,
        int centerIndex,
        int tileCount)
    {
        EnsureSeriesShelfDragScrollAttached();
        var version = ++_seriesShelfTransitionVersion;
        var wasVisible = SeriesShelfOverlay.IsVisible;
        SeriesShelfOverlay.IsHitTestVisible = true;
        SeriesShelfTitleText.Text = title;
        SeriesShelfCountText.Text = countLabel;
        SeriesShelfItemsHost.Children.Clear();
        foreach (var tile in tiles)
            SeriesShelfItemsHost.Children.Add(tile);
        _seriesShelfTileCount = Math.Max(0, tileCount);
        _seriesShelfPendingCenterIndex = Math.Clamp(centerIndex, 0, Math.Max(0, _seriesShelfTileCount - 1));
        SeriesShelfScrollViewer.InvalidateMeasure();
        if (!wasVisible)
        {
            SeriesShelfOverlay.Opacity = 0;
            SeriesShelfPanel.RenderTransform = TransformOperations.Parse("scale(0.96)");
        }
        SeriesShelfOverlay.IsVisible = true;
        UpdateSeriesShelfOverlayPlacement();
        Dispatcher.UIThread.Post(() =>
        {
            if (version != _seriesShelfTransitionVersion || !SeriesShelfOverlay.IsVisible)
                return;
            SeriesShelfOverlay.Opacity = 1;
            SeriesShelfPanel.RenderTransform = TransformOperations.Parse("scale(1)");
        }, DispatcherPriority.Render);
        SeriesShelfOverlay.Focus();
    }

    private void CloseSeriesShelfOverlay(bool immediate = false)
    {
        if (!SeriesShelfOverlay.IsVisible) return;
        var version = ++_seriesShelfTransitionVersion;
        SeriesShelfOverlay.Opacity = 0;
        SeriesShelfPanel.RenderTransform = TransformOperations.Parse("scale(0.96)");
        if (immediate)
        {
            SeriesShelfOverlay.IsVisible = false;
            SeriesShelfOverlay.IsHitTestVisible = true;
            ResetSeriesShelfSession();
            return;
        }

        SeriesShelfOverlay.IsHitTestVisible = false;
        _ = FinishCloseSeriesShelfOverlayAsync(version);
    }

    private async Task FinishCloseSeriesShelfOverlayAsync(int version)
    {
        await Task.Delay(190);
        if (version != _seriesShelfTransitionVersion || !SeriesShelfOverlay.IsVisible)
            return;
        SeriesShelfOverlay.IsVisible = false;
        SeriesShelfOverlay.IsHitTestVisible = true;
        ResetSeriesShelfSession();
    }

    private void ResetSeriesShelfSession()
    {
        foreach (var cleanup in _seriesShelfCleanupActions)
            cleanup();
        _seriesShelfCleanupActions.Clear();
        _seriesShelfHeldCards.Clear();
        _seriesShelfActiveStack = null;
        _seriesShelfPendingCenterIndex = null;
        _seriesShelfTileCount = 0;
        ResetSeriesShelfSelectionState();
        ResetSeriesShelfDragState();
        SeriesShelfItemsHost.Children.Clear();
        SeriesShelfItemsHost.Margin = new Thickness(0);
    }

    private void UpdateSeriesShelfOverlayPlacement()
    {
        if (!SeriesShelfOverlay.IsVisible) return;

        SeriesShelfOverlay.Margin = new Thickness(0);
        Control shelfClip = LibraryWorkspace.IsVisible
            ? (BookGrid.IsVisible ? (Control)BookGrid : BookList.IsVisible ? BookList : LibraryContentHost)
            : (DeviceBookGridScroll.IsVisible ? DeviceBookGridScroll : DeviceBookListScroll);

        var bottomOffset = LibraryWorkspace.IsVisible ? 28d : DevicePage.Margin.Bottom;
        if (shelfClip.IsVisible
            && shelfClip.Bounds.Height > 0
            && LibraryRoot.Bounds.Height > 0
            && shelfClip.TranslatePoint(new Point(0, shelfClip.Bounds.Height), LibraryRoot) is { } shelfBottom)
        {
            bottomOffset = Math.Max(0d, LibraryRoot.Bounds.Height - shelfBottom.Y);
        }

        if (Math.Abs(SeriesShelfPanel.Margin.Bottom - bottomOffset) > 0.25
            || Math.Abs(SeriesShelfPanel.Margin.Left - 28d) > 0.25)
        {
            SeriesShelfPanel.Margin = new Thickness(28, 24, 28, bottomOffset);
        }

        var sidebarWidth = LibrarySidebar.Bounds.Width > 0 ? LibrarySidebar.Bounds.Width : 200d;
        var col1Width = LibraryRoot.Bounds.Width > 0
            ? Math.Max(400d, LibraryRoot.Bounds.Width - sidebarWidth)
            : 1094d;
        SeriesShelfScrollViewer.Width = double.NaN;
        SeriesShelfScrollViewer.MaxWidth = Math.Max(SeriesTileWidth, Math.Min(920d, col1Width - 96d));
        SeriesShelfItemsHost.Margin = new Thickness(0);
    }

    private void SeriesShelfScrollViewer_LayoutUpdated(object? sender, EventArgs e)
    {
        UpdateSeriesShelfOverlayPlacement();
        TryApplyPendingSeriesShelfCenterScroll();
    }

    private void TryApplyPendingSeriesShelfCenterScroll()
    {
        if (!SeriesShelfOverlay.IsVisible || _seriesShelfPendingCenterIndex is not { } pendingIndex)
            return;

        var viewportWidth = SeriesShelfScrollViewer.Viewport.Width;
        var extentWidth = SeriesShelfScrollViewer.Extent.Width;
        var expectedExtent = _seriesShelfTileCount * SeriesTileWidth
            + Math.Max(0, _seriesShelfTileCount - 1) * SeriesTileSpacing;
        if (viewportWidth <= 0 || extentWidth <= 0 || extentWidth + 1 < expectedExtent)
            return;

        var maxOffset = Math.Max(0d, extentWidth - viewportWidth);
        if (maxOffset <= 0)
        {
            if (Math.Abs(SeriesShelfScrollViewer.Offset.X) > 0.5)
                SeriesShelfScrollViewer.Offset = new Vector(0, 0);
            _seriesShelfPendingCenterIndex = null;
            return;
        }

        var targetCenter = pendingIndex * SeriesTilePitch + SeriesTileWidth / 2d;
        var targetX = Math.Clamp(targetCenter - viewportWidth / 2d, 0d, maxOffset);
        if (Math.Abs(SeriesShelfScrollViewer.Offset.X - targetX) > 0.5)
            SeriesShelfScrollViewer.Offset = new Vector(targetX, 0);
        _seriesShelfPendingCenterIndex = null;
    }

    private Control BuildSeriesVolumeTile(
        string title,
        string authors,
        string formatLabel,
        Func<Bitmap?> getCover,
        INotifyPropertyChanged? coverNotifier,
        string? coverPropertyName,
        string? readActionLabel,
        string? currentLabel,
        string? readingBadgeLabel,
        Func<bool> isSelected,
        Func<bool> isCurrent,
        Func<bool> isMultiSelected,
        Action<Action<bool, bool, bool>>? registerStateUpdater,
        Control? statusBadges,
        Func<Task> onActivate,
        Func<Task>? onOpenReader,
        Action<Control, ContextRequestedEventArgs>? onContextRequested)
    {
        var coverLayer = new Grid { Background = Brushes.Transparent };
        coverLayer.Children.Add(new TextBlock
        {
            Text = "BOOK",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = AppAppearanceResources.GetBrush("MutedInkBrush"),
            FontSize = 15,
            IsHitTestVisible = false
        });

        var coverImageControl = new Image
        {
            Stretch = Stretch.UniformToFill
        };
        coverLayer.Children.Add(coverImageControl);

        void SyncCover()
        {
            var bitmap = getCover();
            coverImageControl.Source = bitmap;
            coverImageControl.IsVisible = bitmap is not null;
        }
        SyncCover();

        Border? currentBadge = null;
        if (!string.IsNullOrWhiteSpace(currentLabel))
        {
            currentBadge = new Border
            {
                Classes = { "seriesCurrentBadge" },
                Background = AppAppearanceResources.GetBrush("InkBrush"),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 2),
                Margin = new Thickness(0, 0, 6, 6),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                IsVisible = isCurrent(),
                Child = new TextBlock
                {
                    Text = currentLabel,
                    FontSize = 10,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = AppAppearanceResources.GetBrush("PaperBrush")
                }
            };
            coverLayer.Children.Add(currentBadge);
        }

        Border? statusPillBadge = null;
        if (!string.IsNullOrWhiteSpace(readingBadgeLabel))
        {
            statusPillBadge = new Border
            {
                Background = AppAppearanceResources.GetBrush("PaperBrush"),
                BorderBrush = AppAppearanceResources.GetBrush("HairlineBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(6, 2),
                Margin = new Thickness(0, 6, 6, 0),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                IsHitTestVisible = false,
                IsVisible = !isCurrent() || readingBadgeLabel != currentLabel,
                Child = new TextBlock
                {
                    Text = readingBadgeLabel,
                    FontSize = 9.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = AppAppearanceResources.GetBrush("InkBrush")
                }
            };
            coverLayer.Children.Add(statusPillBadge);
        }

        var multiSelectCheckBadge = new Border
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(6),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            CornerRadius = new CornerRadius(10),
            Background = AppAppearanceResources.GetBrush("InkBrush"),
            IsHitTestVisible = false,
            IsVisible = isMultiSelected(),
            Child = new TextBlock
            {
                Text = "✓",
                FontSize = 11,
                FontWeight = FontWeight.Bold,
                Foreground = AppAppearanceResources.GetBrush("PaperBrush"),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            }
        };
        coverLayer.Children.Add(multiSelectCheckBadge);

        Button? readButton = null;
        if (onOpenReader is not null && !string.IsNullOrWhiteSpace(readActionLabel))
        {
            readButton = new Button
            {
                Classes = { "coverReadAction", "bookCoverRead" },
                Content = readActionLabel,
                IsVisible = isSelected()
            };
            readButton.Click += async (_, e) =>
            {
                if (_seriesShelfSuppressTileClick || _seriesShelfDragActive)
                {
                    _seriesShelfSuppressTileClick = false;
                    e.Handled = true;
                    return;
                }
                e.Handled = true;
                await onOpenReader();
            };
            coverLayer.Children.Add(readButton);
        }

        var coverBorder = new Border
        {
            Classes = { "bookCover" },
            Width = 140,
            Height = 196,
            Background = AppAppearanceResources.GetBrush("PressedBrush"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = coverLayer
        };

        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 13,
            LineHeight = 17,
            FontWeight = FontWeight.SemiBold,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var authorsText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(authors) ? formatLabel : authors,
            FontSize = 11,
            LineHeight = 14,
            Foreground = AppAppearanceResources.GetBrush("MutedInkBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var metaText = new TextBlock
        {
            Text = formatLabel,
            FontSize = 10,
            LineHeight = 12,
            Foreground = AppAppearanceResources.GetBrush("SubtleInkBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var cardStack = new StackPanel { Spacing = 0 };
        cardStack.Children.Add(coverBorder);
        var captionGrid = new Grid
        {
            Margin = new Thickness(2, 8, 2, 0),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto")
        };
        Grid.SetRow(titleText, 0);
        Grid.SetColumnSpan(titleText, 2);
        Grid.SetRow(authorsText, 1);
        Grid.SetColumn(authorsText, 0);
        authorsText.Margin = new Thickness(0, 2, 0, 0);
        Grid.SetRow(metaText, 2);
        Grid.SetColumn(metaText, 0);
        metaText.Margin = new Thickness(0, 2, 0, 0);
        captionGrid.Children.Add(titleText);
        captionGrid.Children.Add(authorsText);
        captionGrid.Children.Add(metaText);
        if (statusBadges is not null)
        {
            Grid.SetRow(statusBadges, 1);
            Grid.SetRowSpan(statusBadges, 2);
            Grid.SetColumn(statusBadges, 1);
            captionGrid.Children.Add(statusBadges);
        }
        cardStack.Children.Add(captionGrid);

        var outlineBorder = new Border
        {
            Classes = { "bookOutline" },
            BorderBrush = AppAppearanceResources.GetBrush(isSelected() || isCurrent() ? "InkBrush" : "HairlineBrush"),
            BorderThickness = new Thickness(isCurrent() ? 2 : 1),
            IsHitTestVisible = false
        };

        var root = new Grid
        {
            Width = 140,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Children = { cardStack, outlineBorder }
        };
        AutomationProperties.SetName(root, title);

        var isHovered = false;
        void ApplyTileState(bool selected, bool current, bool multiSelected)
        {
            if (readButton is not null)
                readButton.IsVisible = selected && !multiSelected;
            if (currentBadge is not null)
                currentBadge.IsVisible = current;
            if (statusPillBadge is not null)
                statusPillBadge.IsVisible = !current || readingBadgeLabel != currentLabel;
            multiSelectCheckBadge.IsVisible = multiSelected;
            outlineBorder.BorderThickness = new Thickness(current || multiSelected ? 2 : 1);
            outlineBorder.BorderBrush = AppAppearanceResources.GetBrush(selected || current || multiSelected || isHovered ? "InkBrush" : "HairlineBrush");
        }
        registerStateUpdater?.Invoke(ApplyTileState);

        if (coverNotifier is not null)
        {
            void OnCoverPropertyChanged(object? _, PropertyChangedEventArgs e)
            {
                if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == coverPropertyName)
                    SyncCover();
            }

            coverNotifier.PropertyChanged += OnCoverPropertyChanged;
            var detached = false;
            void CleanupSubscription()
            {
                if (detached) return;
                detached = true;
                coverNotifier.PropertyChanged -= OnCoverPropertyChanged;
            }
            _seriesShelfCleanupActions.Add(CleanupSubscription);
            root.DetachedFromVisualTree += (_, _) => CleanupSubscription();
        }

        root.AttachedToVisualTree += (_, _) => SyncCover();

        root.PointerEntered += (_, _) =>
        {
            isHovered = true;
            coverBorder.Classes.Set("hover", true);
            outlineBorder.BorderBrush = AppAppearanceResources.GetBrush("InkBrush");
        };
        root.PointerExited += (_, _) =>
        {
            isHovered = false;
            coverBorder.Classes.Set("hover", false);
            outlineBorder.BorderBrush = AppAppearanceResources.GetBrush(isSelected() || isCurrent() || isMultiSelected() ? "InkBrush" : "HairlineBrush");
        };
        var leftPressed = false;
        var pressedClickCount = 0;
        root.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(root).Properties.IsLeftButtonPressed) return;
            leftPressed = true;
            pressedClickCount = e.ClickCount;
            _seriesShelfLastPointerHadCtrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
            e.Handled = true;
        };
        root.PointerReleased += async (_, e) =>
        {
            if (!leftPressed || e.InitialPressMouseButton != MouseButton.Left) return;
            leftPressed = false;
            if (_seriesShelfSuppressTileClick || _seriesShelfDragActive)
            {
                _seriesShelfSuppressTileClick = false;
                return;
            }
            e.Handled = true;
            if (pressedClickCount >= 2 && onOpenReader is not null)
                await onOpenReader();
            else
                await onActivate();
        };
        root.PointerCaptureLost += (_, _) => leftPressed = false;
        if (onContextRequested is not null)
            root.ContextRequested += (_, e) =>
            {
                onContextRequested(root, e);
                e.Handled = true;
            };
        return root;
    }

    private void SeriesShelfCloseButton_Click(object? sender, RoutedEventArgs e) =>
        CloseSeriesShelfOverlay();

    private void SeriesShelfOverlay_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source
            && (ReferenceEquals(source, SeriesShelfPanel)
                || source.GetVisualAncestors().Any(ancestor => ReferenceEquals(ancestor, SeriesShelfPanel))))
            return;
        CloseSeriesShelfOverlay();
        e.Handled = true;
    }

    private async void SeriesShelfOverlay_KeyDown(object? sender, KeyEventArgs e) =>
        await HandleSeriesShelfKeyDownAsync(e);
}
