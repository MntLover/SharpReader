using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Multi-volume selection mode, keyboard navigation, and batch actions inside
/// the expanded local series strip overlay.
/// </summary>
public partial class MainWindow
{
    private readonly HashSet<Guid> _seriesShelfSelectedVolumeIds = [];
    private IReadOnlyList<BookCardViewModel> _seriesShelfOrderedVolumes = [];
    private BookCardViewModel? _seriesShelfFocusedVolume;
    private BookCardViewModel? _seriesShelfCurrentFront;
    private readonly List<(BookCardViewModel Volume, Action<bool, bool, bool> UpdateState)> _seriesShelfStateUpdaters = [];
    private bool _seriesShelfMultiSelectMode;
    private bool _seriesShelfLastPointerHadCtrl;

    private bool IsSeriesShelfVolumeMultiSelected(BookCardViewModel volume) =>
        _seriesShelfSelectedVolumeIds.Contains(volume.Book.Id);

    private void ResetSeriesShelfSelectionState()
    {
        _seriesShelfMultiSelectMode = false;
        _seriesShelfSelectedVolumeIds.Clear();
        _seriesShelfOrderedVolumes = [];
        _seriesShelfFocusedVolume = null;
        _seriesShelfCurrentFront = null;
        _seriesShelfStateUpdaters.Clear();
        _seriesShelfLastPointerHadCtrl = false;
        if (SeriesShelfSelectionBar is not null)
            SeriesShelfSelectionBar.IsVisible = false;
        if (SeriesShelfSelectButton is not null)
            SeriesShelfSelectButton.Content = T("选择");
    }

    private void SyncAllSeriesShelfTileStates()
    {
        foreach (var (candidate, updateState) in _seriesShelfStateUpdaters)
        {
            updateState(
                !_seriesShelfMultiSelectMode && ReferenceEquals(candidate, _seriesShelfFocusedVolume),
                ReferenceEquals(candidate, _seriesShelfCurrentFront),
                _seriesShelfSelectedVolumeIds.Contains(candidate.Book.Id));
        }

        if (SeriesShelfSelectionBar is not null)
        {
            var hasMulti = _seriesShelfMultiSelectMode || _seriesShelfSelectedVolumeIds.Count > 0;
            SeriesShelfSelectionBar.IsVisible = hasMulti && _seriesShelfOrderedVolumes.Count > 0;
            SeriesShelfSelectionCountText.Text = T(
                "已选 {0}/{1} 册",
                _seriesShelfSelectedVolumeIds.Count,
                _seriesShelfOrderedVolumes.Count);
        }

        if (SeriesShelfSelectButton is not null)
            SeriesShelfSelectButton.Content = _seriesShelfMultiSelectMode ? T("完成") : T("选择");
    }

    private void ToggleSeriesShelfVolumeSelection(BookCardViewModel volume)
    {
        if (!_seriesShelfSelectedVolumeIds.Add(volume.Book.Id))
            _seriesShelfSelectedVolumeIds.Remove(volume.Book.Id);
        if (_seriesShelfSelectedVolumeIds.Count > 0)
            _seriesShelfMultiSelectMode = true;
        SyncAllSeriesShelfTileStates();
    }

    private IReadOnlyList<BookCardViewModel> GetSeriesShelfSelectedVolumes() =>
        _seriesShelfOrderedVolumes
            .Where(volume => _seriesShelfSelectedVolumeIds.Contains(volume.Book.Id))
            .ToArray();

    private void SeriesShelfSelectButton_Click(object? sender, RoutedEventArgs e)
    {
        _seriesShelfMultiSelectMode = !_seriesShelfMultiSelectMode;
        if (!_seriesShelfMultiSelectMode)
            _seriesShelfSelectedVolumeIds.Clear();
        SyncAllSeriesShelfTileStates();
    }

    private void SeriesShelfActionsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_seriesShelfActiveStack is not { } stack || sender is not Control anchor) return;
        var menu = BuildBookContextMenu(stack);
        menu.Open(anchor);
    }

    private void SeriesShelfSelectAllButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_seriesShelfOrderedVolumes.Count == 0) return;
        if (_seriesShelfSelectedVolumeIds.Count == _seriesShelfOrderedVolumes.Count)
        {
            _seriesShelfSelectedVolumeIds.Clear();
        }
        else
        {
            foreach (var volume in _seriesShelfOrderedVolumes)
                _seriesShelfSelectedVolumeIds.Add(volume.Book.Id);
        }
        _seriesShelfMultiSelectMode = true;
        SyncAllSeriesShelfTileStates();
    }

    private async void SeriesShelfSendSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var volumes = GetSeriesShelfSelectedVolumes();
        if (volumes.Count == 0) return;
        await SendBooksToKindleAsync(volumes);
    }

    private async void SeriesShelfEmailSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var volumes = GetSeriesShelfSelectedVolumes();
        if (volumes.Count == 0) return;
        await SendBooksByEmailAsync(volumes);
    }

    private async void SeriesShelfMarkFinishedSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var volumes = GetSeriesShelfSelectedVolumes();
        if (volumes.Count == 0) return;
        var activeKey = _seriesShelfActiveStack?.SeriesKey;
        await SetBooksReadingStatusBatchAsync(volumes, LibraryReadingStatus.Finished);
        if (!string.IsNullOrWhiteSpace(activeKey) && SeriesShelfOverlay.IsVisible)
        {
            var refreshedStack = ViewModel.ShelfBooks.FirstOrDefault(s =>
                s.IsSeriesStack && string.Equals(s.SeriesKey, activeKey, StringComparison.Ordinal));
            if (refreshedStack is not null)
                ShowLocalSeriesOverlay(refreshedStack);
        }
    }

    private async void SeriesShelfRemoveSelectedFromSeriesButton_Click(object? sender, RoutedEventArgs e)
    {
        var volumes = GetSeriesShelfSelectedVolumes();
        if (volumes.Count == 0) return;
        if (_readerDocument is not null || _readerIsPdf)
        {
            await ShowMessageAsync(T("无法修改系列"), T("当前正在阅读书籍，请先关闭阅读器。"));
            return;
        }

        var enteredGate = false;
        var reopenStackKey = _seriesShelfActiveStack?.SeriesKey;
        try
        {
            await _bookMetadataSaveGate.WaitAsync(_lifetimeCancellation.Token);
            enteredGate = true;
            foreach (var volume in volumes)
            {
                var book = await _library.GetBookAsync(volume.Book.Id, _lifetimeCancellation.Token);
                if (book is null) continue;
                book.Series = null;
                book.SeriesIndex = null;
                await _library.UpdateMetadataAsync(book, _lifetimeCancellation.Token);
            }

            await RefreshLibraryAsync();
            if (!string.IsNullOrWhiteSpace(reopenStackKey))
            {
                var updatedStack = ViewModel.ShelfBooks.FirstOrDefault(s =>
                    s.IsSeriesStack && string.Equals(s.SeriesKey, reopenStackKey, StringComparison.Ordinal));
                if (updatedStack is not null)
                    ShowLocalSeriesOverlay(updatedStack);
                else
                    CloseSeriesShelfOverlay(immediate: true);
            }
            SetTaskStatus(T("已将 {0} 本书移出当前系列。", volumes.Count));
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetTaskStatus(T("移出系列失败：{0}", UiText.Localize(exception.Message)));
            await ShowMessageAsync(T("无法修改系列"), UiText.Localize(exception.Message));
        }
        finally
        {
            if (enteredGate) _bookMetadataSaveGate.Release();
        }
    }

    private async void SeriesShelfDeleteSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var volumes = GetSeriesShelfSelectedVolumes();
        if (volumes.Count == 0) return;
        await DeleteBooksBatchCoreAsync(
            volumes,
            T("选中的 {0} 本书将从书库移除并移入回收站，可恢复。", volumes.Count),
            T("已将 {0} 本书移入回收站。", volumes.Count));
    }

    private async Task HandleSeriesShelfKeyDownAsync(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_seriesShelfMultiSelectMode || _seriesShelfSelectedVolumeIds.Count > 0)
            {
                _seriesShelfMultiSelectMode = false;
                _seriesShelfSelectedVolumeIds.Clear();
                SyncAllSeriesShelfTileStates();
            }
            else
            {
                CloseSeriesShelfOverlay();
            }
            e.Handled = true;
            return;
        }

        if (_seriesShelfOrderedVolumes.Count == 0) return;

        if (e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            var currentIndex = FindSeriesShelfVolumeIndex(_seriesShelfFocusedVolume ?? _seriesShelfCurrentFront);
            if (currentIndex < 0) currentIndex = 0;
            var delta = e.Key == Key.Right ? 1 : -1;
            var nextIndex = Math.Clamp(currentIndex + delta, 0, _seriesShelfOrderedVolumes.Count - 1);
            var target = _seriesShelfOrderedVolumes[nextIndex];
            _seriesShelfFocusedVolume = target;
            _seriesShelfCurrentFront = target;
            SyncAllSeriesShelfTileStates();
            if (_seriesShelfActiveStack is { } activeStack)
            {
                PromoteLocalSeriesVolume(activeStack, target);
                if (ViewModel.ShelfBooks.Contains(target))
                    _seriesShelfActiveStack = target;
            }
            ScrollSeriesShelfTileIntoView(nextIndex);
            return;
        }

        if (e.Key == Key.Enter)
        {
            var target = _seriesShelfFocusedVolume ?? _seriesShelfCurrentFront;
            if (target is null) return;
            e.Handled = true;
            CloseSeriesShelfOverlay(immediate: true);
            await OpenBookAsync(target);
        }
    }

    private int FindSeriesShelfVolumeIndex(BookCardViewModel? volume)
    {
        if (volume is null) return -1;
        for (var i = 0; i < _seriesShelfOrderedVolumes.Count; i++)
        {
            if (_seriesShelfOrderedVolumes[i].Book.Id == volume.Book.Id)
                return i;
        }
        return -1;
    }

    private void ScrollSeriesShelfTileIntoView(int index)
    {
        var viewportWidth = SeriesShelfScrollViewer.Viewport.Width;
        var extentWidth = SeriesShelfScrollViewer.Extent.Width;
        if (viewportWidth <= 0 || extentWidth <= viewportWidth) return;

        var tileLeft = index * SeriesTilePitch;
        var tileRight = tileLeft + SeriesTileWidth;
        var currentX = SeriesShelfScrollViewer.Offset.X;
        var maxOffset = Math.Max(0d, extentWidth - viewportWidth);
        if (tileLeft < currentX)
            SeriesShelfScrollViewer.Offset = new Vector(Math.Clamp(tileLeft, 0d, maxOffset), 0d);
        else if (tileRight > currentX + viewportWidth)
            SeriesShelfScrollViewer.Offset = new Vector(Math.Clamp(tileRight - viewportWidth, 0d, maxOffset), 0d);
    }

    private Control BuildLocalVolumeStatusBadges(BookCardViewModel volume)
    {
        var syncTemplate = Resources.TryGetValue("BookSyncStatusGlyph", out var syncRes)
            ? syncRes as Avalonia.Controls.Templates.IDataTemplate
            : null;
        var presenceTemplate = Resources.TryGetValue("LibraryPresenceGlyph", out var presRes)
            ? presRes as Avalonia.Controls.Templates.IDataTemplate
            : null;

        var panel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };

        if (syncTemplate is not null)
        {
            var syncControl = new ContentControl
            {
                DataContext = volume,
                Content = volume,
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                ContentTemplate = syncTemplate,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsVisible = volume.SyncStatusVisibility
            };
            ToolTip.SetTip(syncControl, volume.SyncStatusLabel);
            AutomationProperties.SetName(syncControl, volume.SyncStatusLabel);
            syncControl.Tapped += BookSyncStatusIcon_Tapped;
            panel.Children.Add(syncControl);
        }

        if (presenceTemplate is not null)
        {
            var presenceControl = new ContentControl
            {
                DataContext = volume,
                Content = volume,
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                ContentTemplate = presenceTemplate,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsVisible = volume.PresenceVisibility
            };
            ToolTip.SetTip(presenceControl, volume.PresenceLabel);
            AutomationProperties.SetName(presenceControl, volume.PresenceLabel);
            panel.Children.Add(presenceControl);
        }

        return panel;
    }

    private Control BuildDeviceVolumeStatusBadges(KindleBookCardViewModel volume)
    {
        var presenceTemplate = Resources.TryGetValue("LibraryPresenceGlyph", out var presRes)
            ? presRes as Avalonia.Controls.Templates.IDataTemplate
            : null;
        var panel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        if (presenceTemplate is not null)
        {
            var presenceControl = new ContentControl
            {
                DataContext = volume,
                Content = volume,
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                ContentTemplate = presenceTemplate,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsVisible = volume.PresenceVisibility
            };
            ToolTip.SetTip(presenceControl, volume.PresenceLabel);
            AutomationProperties.SetName(presenceControl, volume.PresenceLabel);
            panel.Children.Add(presenceControl);
        }
        return panel;
    }

    private static IReadOnlyList<BookCardViewModel> OrderLocalSeriesMembers(BookCardViewModel stack)
    {
        var members = stack.SeriesMembers;
        if (members.Count < 2) return members;

        var stacks = BookSeriesGrouping.Stacks(members.Select(card => new BookSeriesCandidate(
            card.Book.Id.ToString("N"),
            card.Book.Title,
            card.Book.Authors,
            card.Book.Series,
            card.Book.SeriesIndex,
            card.Book.Files
                .Select(file => Path.GetFileNameWithoutExtension(file.RelativePath))
                .ToArray())));
        if (stacks.Count == 1)
        {
            var byId = members.ToDictionary(card => card.Book.Id.ToString("N"), StringComparer.Ordinal);
            return stacks[0].Members.Select(member => byId[member.Id]).ToArray();
        }

        return members
            .OrderBy(card => card.Book.SeriesIndex ?? double.PositiveInfinity)
            .ThenBy(card => card.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(card => card.Book.Id)
            .ToArray();
    }

    private static IReadOnlyList<KindleBookCardViewModel> OrderDeviceSeriesMembers(KindleBookCardViewModel stack)
    {
        var members = stack.SeriesMembers;
        if (members.Count < 2) return members;

        var candidates = BuildDeviceSeriesCandidates(members,
            new Dictionary<string, (string? Series, double? SeriesIndex)>(StringComparer.OrdinalIgnoreCase));
        var stacks = BookSeriesGrouping.Stacks(members.Select(card => candidates[card]));
        if (stacks.Count == 1)
        {
            var byPath = members.ToDictionary(card => card.Book.RelativePath, StringComparer.Ordinal);
            return stacks[0].Members.Select(member => byPath[member.Id]).ToArray();
        }

        return members
            .OrderBy(card => card.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(card => card.Book.RelativePath, StringComparer.Ordinal)
            .ToArray();
    }

    private Task PromoteDeviceSeriesVolume(
        KindleBookCardViewModel stack,
        KindleBookCardViewModel member)
    {
        if (string.IsNullOrWhiteSpace(stack.SeriesKey)) return Task.CompletedTask;
        _deviceSeriesFronts[stack.SeriesKey!] = member.Book.RelativePath;
        RebuildDeviceShelfBooks();
        foreach (var candidate in DeviceBooks) candidate.IsSelected = false;
        SetDeviceShelfCardSelected(member, true);
        _deviceMultiSelectAnchor = member;
        UpdateDeviceBookSelectionUi();
        return Task.CompletedTask;
    }

    private static string SeriesVolumeLabel(double? index, string title) =>
        index is { } position && double.IsFinite(position) && position > 0
            ? $"{position:0.#} · {title}"
            : title;
}
