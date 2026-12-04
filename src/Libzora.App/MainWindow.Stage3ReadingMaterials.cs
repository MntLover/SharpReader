using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

/// <summary>
/// Reading materials and highlights collected from the library and
/// connected devices.
/// </summary>
public partial class MainWindow
{
    private Func<string>? _readingMaterialsStatusTextFactory;
    private Task? _readingMaterialsRefreshTask;
    private bool _readingMaterialsRefreshPending;

    // UI entry points share one load so a rapid refresh does not run the
    // local database queries twice.
    private Task RefreshReadingMaterialsAsync()
    {
        if (_readingMaterialsRefreshTask is not { IsCompleted: false })
            _readingMaterialsRefreshTask = RefreshReadingMaterialsBatchAsync();
        return _readingMaterialsRefreshTask;
    }

    private async Task RefreshReadingMaterialsBatchAsync()
    {
        await Task.Yield();
        do
        {
            _readingMaterialsRefreshPending = false;
            await RefreshReadingMaterialsCoreAsync();
        } while (_readingMaterialsRefreshPending && !_lifetimeCancellation.IsCancellationRequested);
    }

    private void DisposeReadingMaterialProjections()
    {
        foreach (var item in ReadingMaterials.Where(item => item.IsMerged)) item.Dispose();
    }

    private async void ReaderNotesNavigationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (BlockNavigationWhileTransferring()) return;
        SetReadingMaterialsExportMode(false);
        ShowStage3Page(ReadingMaterialsPage);
        ReadingMaterialsPageTitle.Text = T("笔记书签");
        SetReadingMaterialsStatus(() => T("统一浏览本地书籍的划线、笔记、批注和读后思考。"), visible: false);
        ReadingMaterialsNotesActions.IsVisible = true;
        ReadingMaterialsSummaryBorder.IsVisible = true;
        await RefreshReadingMaterialsAsync();
    }

    private void ExportReadingMaterialsToggleButton_Click(object? sender, RoutedEventArgs e)
        => SetReadingMaterialsExportMode(!_readingMaterialsExportMode);

    private void CancelReadingMaterialsExportButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_readingMaterialsExportInProgress) return;
        SetReadingMaterialsExportMode(false);
        ExportReadingMaterialsToggleButton.Focus();
    }

    private void SetReadingMaterialsExportMode(bool enabled)
    {
        _readingMaterialsExportMode = enabled;
        SetReadingMaterialsSelection(false);
        if (enabled)
            foreach (var item in ReadingMaterials) item.IsSelected = true;
        ReadingMaterialsExportPanel.IsVisible = enabled;
        SelectAllReadingMaterialsButton.IsVisible = enabled;
        ExportReadingMaterialsToggleButton.IsVisible = !enabled;
        ReadingMaterialsLocateButton.IsVisible = !enabled;
        DeleteReadingMaterialsButton.IsVisible = !enabled;
        RefreshReadingMaterialsButton.IsVisible = !enabled;
        ReadingMaterialsSummaryText.IsVisible = !enabled;
        ReadingMaterialsExportSummaryText.IsVisible = enabled;
        ApplyReadingMaterialsFilter();
    }

    private bool TryExitReadingMaterialsExport(KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !_readingMaterialsExportMode
            || !ReadingMaterialsPage.IsVisible || ReaderRoot.IsVisible
            || _readingMaterialsExportInProgress
            || _bookRemovalCompletion is not null || _deviceDuplicateCompletion is not null)
            return false;
        // Esc closes either filter menu first, then leaves export on the next press.
        if (ReadingMaterialsSourceBox.IsDropDownOpen || ReadingMaterialsTypeBox.IsDropDownOpen) return false;
        SetReadingMaterialsExportMode(false);
        ExportReadingMaterialsToggleButton.Focus();
        e.Handled = true;
        return true;
    }

    private async Task RefreshReadingMaterialsCoreAsync()
    {
        var selectedKeys = _allStage3ReadingMaterials.Where(item => item.IsSelected)
            .Select(GetReadingMaterialSelectionKey).ToHashSet();
        RememberReadingMaterialGroupStates();
        DisposeReadingMaterialProjections();
        foreach (var item in _allStage3ReadingMaterials) item.Dispose();
        _allStage3ReadingMaterials.Clear();
        ReadingMaterials.Clear();
        foreach (var group in ReadingMaterialGroups) group.Dispose();
        ReadingMaterialGroups.Clear();
        _readingMaterialCoverPaths.Clear();
        try
        {
            var annotations = await _readerData.GetAllAnnotationsAsync(
                _lifetimeCancellation.Token,
                MaxReadingMaterials);
            var bookmarks = await _readerData.GetAllBookmarksAsync(
                _lifetimeCancellation.Token,
                MaxReadingMaterials);
            var reflections = (await _readerData.GetAllBookReflectionsAsync(
                    _lifetimeCancellation.Token,
                    MaxReadingMaterials))
                .Where(reflection => !string.IsNullOrWhiteSpace(reflection.Content))
                .ToArray();
            var readingMaterialsTruncated = annotations.Count >= MaxReadingMaterials
                || bookmarks.Count >= MaxReadingMaterials
                || reflections.Length >= MaxReadingMaterials;
            var materialBookIds = annotations.Select(annotation => annotation.BookId)
                .Concat(bookmarks.Select(bookmark => bookmark.BookId))
                .Concat(reflections.Select(reflection => reflection.BookId))
                .Distinct()
                .ToArray();
            var displayInfos = await _library.GetBookDisplayInfosAsync(
                materialBookIds,
                _lifetimeCancellation.Token);
            var titles = displayInfos.ToDictionary(pair => pair.Key, pair => pair.Value.Title);
            foreach (var info in displayInfos.Values)
            {
                if (string.IsNullOrWhiteSpace(info.CoverPath)) continue;
                var path = Path.GetFullPath(Path.Combine(_paths.Data, info.CoverPath));
                if (File.Exists(path))
                    _readingMaterialCoverPaths[BuildReadingMaterialCoverKey(ReadingMaterialSource.Local, info.Title)] = path;
            }
            var chapterTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var bookId in annotations.Select(annotation => annotation.BookId)
                .Concat(bookmarks.Select(bookmark => bookmark.BookId))
                .Distinct())
            {
                foreach (var chunk in await _readerData.GetBookOverviewChunksAsync(
                             bookId,
                             256,
                             _lifetimeCancellation.Token))
                {
                    if (string.IsNullOrWhiteSpace(chunk.ChapterTitle)) continue;
                    chapterTitles.TryAdd(
                        BuildReadingMaterialChapterKey(chunk.BookFileId, chunk.ChapterPath),
                        chunk.ChapterTitle.Trim());
                }
            }
            foreach (var annotation in annotations)
            {
                var chapter = ResolveReadingMaterialChapterLabel(annotation.BookFileId, annotation.ChapterPath, chapterTitles);
                _allStage3ReadingMaterials.Add(new Stage3ReadingMaterialViewModel(
                    ReadingMaterialSource.Local,
                    titles.GetValueOrDefault(annotation.BookId, T("已删除的本地书籍")),
                    string.IsNullOrWhiteSpace(annotation.Note) ? "划线" : "划线与笔记",
                    chapter,
                    $"{annotation.ChapterPath} · {annotation.StartOffset}-{annotation.EndOffset}",
                    annotation.SelectedText,
                    annotation.Note,
                    annotation.UpdatedAt,
                    annotation,
                    null)
                {
                    IsDeletedBook = !displayInfos.TryGetValue(annotation.BookId, out var info) || info.IsDeleted
                });
            }
            foreach (var bookmark in bookmarks)
            {
                var chapter = !string.IsNullOrWhiteSpace(bookmark.Title)
                    ? bookmark.Title.Trim()
                    : ResolveReadingMaterialChapterLabel(bookmark.BookFileId, bookmark.ChapterPath, chapterTitles);
                var location = bookmark.ScrollPosition is { } pos
                    ? $"{bookmark.ChapterPath} · {pos}"
                    : bookmark.ChapterPath;
                _allStage3ReadingMaterials.Add(new Stage3ReadingMaterialViewModel(
                    ReadingMaterialSource.Local,
                    titles.GetValueOrDefault(bookmark.BookId, T("已删除的本地书籍")),
                    "书签",
                    chapter,
                    location,
                    !string.IsNullOrWhiteSpace(bookmark.Quote) ? bookmark.Quote : chapter,
                    string.Empty,
                    bookmark.CreatedAt,
                    null,
                    null,
                    localBookmark: bookmark)
                {
                    IsDeletedBook = !displayInfos.TryGetValue(bookmark.BookId, out var info) || info.IsDeleted
                });
            }
            foreach (var reflection in reflections)
            {
                _allStage3ReadingMaterials.Add(new Stage3ReadingMaterialViewModel(
                    ReadingMaterialSource.Local,
                    titles.GetValueOrDefault(reflection.BookId, T("已删除的本地书籍")),
                    "读后思考",
                    "读后思考",
                    "书籍级",
                    string.Empty,
                    BookReflectionEditorSurface.NormalizeMarkdown(reflection.Content),
                    reflection.UpdatedAt,
                    null,
                    null,
                    localReflection: reflection)
                {
                    IsDeletedBook = !displayInfos.TryGetValue(reflection.BookId, out var info) || info.IsDeleted
                });
            }

            if (_readingMaterialsExportMode)
                foreach (var item in _allStage3ReadingMaterials)
                    item.IsSelected = selectedKeys.Contains(GetReadingMaterialSelectionKey(item));
            ApplyReadingMaterialsFilter();
            _readingMaterialsDirty = false;
            if (readingMaterialsTruncated)
            {
                SetReadingMaterialsStatus(
                    () => T("本地资料已读取{0}", T("（已限制最多 {0} 条）", MaxReadingMaterials)),
                    visible: true);
            }
            else
            {
                SetReadingMaterialsStatus(() => T("本地资料已读取"), visible: false);
            }
        }
        catch (OperationCanceledException)
        {
            // Disconnect/eject and task-record cancellation stop the read-only scan.
        }
        catch (Exception exception)
        {
            var errorMessage = exception.Message;
            SetReadingMaterialsStatus(() => T("读取阅读资料失败：{0}", UiText.Localize(errorMessage)), visible: true);
        }
    }

    private void ApplyReadingMaterialsFilter()
    {
        if (!_stage3Ready
            || ReadingMaterialsSearchBox is null
            || ReadingMaterialsSourceBox is null
            || ReadingMaterialsEmptyText is null
            || ReadingMaterialsStatusText is null)
            return;
        var source = (ReadingMaterialsSourceBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        var selectedType = (ReadingMaterialsTypeBox?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        var kindFilter = selectedType switch
        {
            "highlight" => (ReadingMaterialKind?)ReadingMaterialKind.Highlight,
            "note" => ReadingMaterialKind.Note,
            "bookmark" => ReadingMaterialKind.Bookmark,
            "reflection" => ReadingMaterialKind.Reflection,
            _ => null
        };
        var query = ReadingMaterialsSearchBox.Text?.Trim() ?? string.Empty;
        RememberReadingMaterialGroupStates();

        var filtered = _allStage3ReadingMaterials
            .Where(item => source == "all" || item.Source == ReadingMaterialSource.Local)
            .Where(item => kindFilter is null || item.Kind == kindFilter)
            .Where(item => query.Length == 0 || item.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(item => item.UpdatedAt ?? DateTimeOffset.MinValue)
            .ToArray();
        var projected = filtered;
        DisposeReadingMaterialProjections();
        ReadingMaterials.Clear();
        foreach (var item in projected)
        {
            item.IsExportMode = _readingMaterialsExportMode;
            ReadingMaterials.Add(item);
        }
        foreach (var group in ReadingMaterialGroups) group.Dispose();
        ReadingMaterialGroups.Clear();
        var grouped = source == "all"
            ? projected.GroupBy(item => item.BookGroupKey, StringComparer.CurrentCultureIgnoreCase)
                .Select(items => (Source: items.First().Source, Title: items.First().BookTitle, GroupKey: items.First().BookGroupKey, Items: items.ToArray(), IsMixed: items.SelectMany(item => item.SourceItems).Select(item => item.Source).Distinct().Count() > 1))
            : projected.GroupBy(item => (item.Source, item.BookGroupKey), new ReadingMaterialGroupKeyComparer())
                .Select(items => (Source: items.Key.Source, Title: items.First().BookTitle, GroupKey: items.First().BookGroupKey, Items: items.ToArray(), IsMixed: false));
        foreach (var group in grouped
            .Select(items => new Stage3ReadingMaterialGroupViewModel(
                items.Source,
                items.Title,
                items.Items,
                GetReadingMaterialCoverPathForGroup(items.Items),
                isExpanded: _readingMaterialGroupStates.TryGetValue((items.Source, items.GroupKey), out var wasExpanded)
                    ? wasExpanded
                    : !_appSettings.ReadingMaterialsCollapsedByDefault,
                isMixedSource: items.IsMixed,
                isExportMode: _readingMaterialsExportMode))
            .OrderByDescending(group => group.Items.Max(item => item.UpdatedAt ?? DateTimeOffset.MinValue)))
        {
            ReadingMaterialGroups.Add(group);
        }
        ReadingMaterialsEmptyText.IsVisible = filtered.Length == 0;
        ReadingMaterialsEmptyText.Text = T("没有符合条件的划线、笔记、批注与读后思考");
        var localCount = filtered.Count(item => item.Source == ReadingMaterialSource.Local);
        ReadingMaterialsSummaryText.Text = T("本地 {0} 条 · 当前显示 {1} 条", localCount, projected.Length);
        UpdateReadingMaterialsActionState();
    }

    private void ReadingMaterialsSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyReadingMaterialsFilter();
    private void ReadingMaterialsSourceBox_SelectionChanged(object? sender, SelectionChangedEventArgs e) => ApplyReadingMaterialsFilter();
    private void ReadingMaterialsTypeBox_SelectionChanged(object? sender, SelectionChangedEventArgs e) => ApplyReadingMaterialsFilter();

    private void RefreshReadingMaterialsLocalizedText()
    {
        if (ReadingMaterialsPageTitle is not null)
            ReadingMaterialsPageTitle.Text = T("笔记书签");
        if (ReadingMaterialsStatusText is not null && _readingMaterialsStatusTextFactory is { } textFactory)
            ReadingMaterialsStatusText.Text = textFactory();
    }

    private void SetReadingMaterialsStatus(Func<string> textFactory, bool visible = true)
    {
        _readingMaterialsStatusTextFactory = textFactory;
        if (ReadingMaterialsStatusText is null) return;
        ReadingMaterialsStatusText.Text = textFactory();
        ReadingMaterialsStatusText.IsVisible = visible;
    }

    private void SelectAllReadingMaterialsButton_Click(object? sender, RoutedEventArgs e)
    {
        var selectAll = ReadingMaterials.Count > 0 && ReadingMaterials.Any(item => !item.IsSelected);
        foreach (var item in ReadingMaterials)
            item.IsSelected = selectAll;
        UpdateReadingMaterialsActionState();
    }

    private void SetReadingMaterialsSelection(bool isSelected)
    {
        foreach (var item in _allStage3ReadingMaterials)
            item.IsSelected = isSelected;
    }

    private static (ReadingMaterialSource Source, string? DeviceId, string Id)
        GetReadingMaterialSelectionKey(Stage3ReadingMaterialViewModel item) =>
        (item.Source, item.SourceDeviceId, item.LocalAnnotation?.Id.ToString("N")
            ?? item.LocalBookmark?.Id.ToString("N")
            ?? item.LocalReflection?.BookId.ToString("N") ?? item.KindleClipping?.Id ?? string.Empty);

    private void ReadingMaterialSelectionChanged(object? sender, RoutedEventArgs e)
    {
        UpdateReadingMaterialsActionState();
    }

    private static bool CanDeleteReadingMaterial(Stage3ReadingMaterialViewModel item) =>
        item.SourceItems.All(source => source.CanDelete);

    private void UpdateReadingMaterialsActionState()
    {
        var selected = ReadingMaterials.Where(item => item.IsSelected).ToArray();
        DeleteReadingMaterialsButton.IsEnabled = !_readingMaterialsExportMode && selected.Length > 0
            && selected.All(CanDeleteReadingMaterial);
        ToolTip.SetTip(DeleteReadingMaterialsButton, selected.Any(item => !CanDeleteReadingMaterial(item))
            ? T("所选设备笔记仅支持读取和导出，或来源设备已断开。") : DeleteReadingMaterialsButton.Content);
        ReadingMaterialsLocateButton.IsEnabled = !_readingMaterialsExportMode
            && selected.Any(item => item.LocalAnnotation is not null || item.LocalBookmark is not null);
        if (SelectAllReadingMaterialsButton is not null)
        {
            SelectAllReadingMaterialsButton.Content = ReadingMaterials.Count > 0
                && ReadingMaterials.All(item => item.IsSelected)
                ? T("取消全选")
                : T("全选");
            SelectAllReadingMaterialsButton.IsEnabled = ReadingMaterials.Count > 0
                && !_readingMaterialsExportInProgress;
        }
        var canExport = _readingMaterialsExportMode && selected.Length > 0
            && !_readingMaterialsExportInProgress;
        ExportReadingMaterialsMarkdownButton.IsEnabled = canExport;
        ExportReadingMaterialsTextButton.IsEnabled = canExport;
        CancelReadingMaterialsExportButton.IsEnabled = !_readingMaterialsExportInProgress;
        if (ReadingMaterialsExportSummaryText is not null)
            ReadingMaterialsExportSummaryText.Text =
                T("已选 {0} 条 · 当前显示 {1} 条", selected.Length, ReadingMaterials.Count);
    }

    private void ReadingMaterialGroupToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Stage3ReadingMaterialGroupViewModel group })
        {
            // Expanding/collapsing is not a selection gesture. Collapsing also
            // releases a previous context-menu selection so its underline
            // returns to the default hairline.
            if (group.IsExpanded) group.IsRowSelected = false;
            group.IsExpanded = !group.IsExpanded;
        }
    }

    private void MarkReadingMaterialsDirty()
    {
        _readingMaterialsDirty = true;
        if (_readingMaterialsRefreshTask is { IsCompleted: false }) _readingMaterialsRefreshPending = true;
    }

    private void RememberReadingMaterialGroupStates()
    {
        foreach (var group in ReadingMaterialGroups)
            _readingMaterialGroupStates[(group.Source, group.Items[0].BookGroupKey)] = group.IsExpanded;
    }

    private async Task RefreshReadingMaterialsIfDirtyAsync()
    {
        if (!_readingMaterialsDirty || !ReadingMaterialsPage.IsVisible) return;
        await RefreshReadingMaterialsAsync();
    }

    private async void ReadingMaterialsLocateButton_Click(object? sender, RoutedEventArgs e)
    {
        var item = ReadingMaterials.FirstOrDefault(candidate => candidate.IsSelected);
        if (item is null)
        {
            SetReadingMaterialsStatus(() => T("请先勾选一条本地批注。"), visible: true);
            return;
        }
        await LocateReadingMaterialAsync(item);
    }

    private void ReadingMaterialEntry_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_readingMaterialsExportMode
            || sender is not Control { DataContext: Stage3ReadingMaterialViewModel item }
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (e.Source is Visual source && source.GetVisualAncestors().OfType<Button>().Any())
            return;

        var additive = (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        if (additive)
        {
            item.IsSelected = !item.IsSelected;
        }
        else
        {
            var wasSoleSelected = item.IsSelected && ReadingMaterials.Count(candidate => candidate.IsSelected) == 1;
            var sourceItems = item.SourceItems;
            foreach (var candidate in _allStage3ReadingMaterials)
                candidate.IsSelected = !wasSoleSelected && sourceItems.Contains(candidate);
        }
        UpdateReadingMaterialsActionState();
    }

    private async void ReadingMaterialEntry_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: Stage3ReadingMaterialViewModel item }) return;
        e.Handled = true;
        await OpenReadingMaterialAsync(item);
    }

    private async void ReadingMaterialOpenButton_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Control { DataContext: Stage3ReadingMaterialViewModel item })
            await OpenReadingMaterialAsync(item);
    }

    private async void ReadingMaterialDeleteButton_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Control { DataContext: Stage3ReadingMaterialViewModel item })
            await DeleteReadingMaterialsAsync([item]);
    }

    private async Task OpenReadingMaterialAsync(Stage3ReadingMaterialViewModel item)
    {
        if (item.LocalReflection is { } reflection)
        {
            await OpenBookReflectionFromReadingMaterialsAsync(reflection);
            return;
        }
        await LocateReadingMaterialAsync(item);
    }

    private void ReadingMaterialEntry_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is not Border border
            || border.DataContext is not Stage3ReadingMaterialViewModel { IsBookReflection: true } item
            || string.IsNullOrWhiteSpace(item.ReflectionPreviewMarkdown))
            return;

        CloseReadingMaterialPreviewPopup();
        var preview = new KreaderMarkdownTextBlock
        {
            Width = 330,
            Markdown = item.ReflectionPreviewMarkdown,
            FontSize = 12,
            Foreground = AppAppearanceResources.GetBrush("InkBrush"),
            TextWrapping = TextWrapping.Wrap
        };
        var host = new Border
        {
            Width = 360,
            MaxHeight = 300,
            Padding = new Thickness(14),
            Background = AppAppearanceResources.GetBrush("PaperBrush"),
            BorderBrush = AppAppearanceResources.GetBrush("InkBrush"),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Child = new ScrollViewer
            {
                MaxHeight = 270,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = preview
            }
        };
        _readingMaterialPreviewTarget = border;
        _readingMaterialPreviewPopup = new Popup
        {
            Child = host,
            PlacementTarget = border,
            Placement = PlacementMode.Pointer,
            HorizontalOffset = 6,
            VerticalOffset = 6,
            IsLightDismissEnabled = false,
            ShouldUseOverlayLayer = false,
            TakesFocusFromNativeControl = false,
            IsHitTestVisible = false
        };
        _readingMaterialPreviewPopup.IsOpen = true;
    }

    private void ReadingMaterialEntry_PointerExited(object? sender, PointerEventArgs e)
    {
        if (ReferenceEquals(sender, _readingMaterialPreviewTarget))
            CloseReadingMaterialPreviewPopup();
    }

    private void CloseReadingMaterialPreviewPopup()
    {
        if (_readingMaterialPreviewPopup is not null)
        {
            _readingMaterialPreviewPopup.IsOpen = false;
            _readingMaterialPreviewPopup.Child = null;
        }

        _readingMaterialPreviewPopup = null;
        _readingMaterialPreviewTarget = null;
    }

    private async Task LocateReadingMaterialAsync(Stage3ReadingMaterialViewModel item)
    {
        var targetBookId = item.LocalAnnotation?.BookId ?? item.LocalBookmark?.BookId;
        var targetBookFileId = item.LocalAnnotation?.BookFileId ?? item.LocalBookmark?.BookFileId;
        if (targetBookId is not { } bookId || targetBookFileId is not { } bookFileId)
        {
            var isReflection = item.LocalReflection is not null;
            SetReadingMaterialsStatus(
                () => isReflection
                    ? T("读后思考没有可在正文中定位的位置，请双击打开书籍详情。")
                    : T("设备笔记没有可在电脑端定位的正文位置。"),
                visible: true);
            return;
        }

        var card = ViewModel.Books.FirstOrDefault(candidate => candidate.Book.Id == bookId);
        var temporaryCard = false;
        if (card is null)
        {
            var book = await _library.GetBookAsync(bookId, _lifetimeCancellation.Token);
            if (book is not null)
            {
                card = new BookCardViewModel(book, _paths.Data);
                temporaryCard = true;
            }
        }
        var file = card?.Book.Files.FirstOrDefault(candidate => candidate.Id == bookFileId);
        if (card is null || file is null)
        {
            if (temporaryCard) card?.Dispose();
            SetReadingMaterialsStatus(() => T("找不到这条批注对应的本地书籍文件。"), visible: true);
            return;
        }

        await OpenBookAtLocationAsync(
            card,
            file,
            new ReaderOpenLocation(item.LocalAnnotation, item.LocalBookmark));
        if (temporaryCard) card.Dispose();
    }

    private static string BuildReadingMaterialCoverKey(ReadingMaterialSource source, string title) =>
        $"{source}\u001F{title}";

    private static string BuildReadingMaterialChapterKey(Guid bookFileId, string? chapterPath) =>
        $"{bookFileId:N}\u001F{(chapterPath ?? string.Empty).Replace('\\', '/').TrimStart('/')}";

    private static string ResolveReadingMaterialChapterLabel(
        Guid bookFileId,
        string chapterPath,
        IReadOnlyDictionary<string, string> chapterTitles)
    {
        if (chapterTitles.TryGetValue(
                BuildReadingMaterialChapterKey(bookFileId, chapterPath),
                out var title)
            && !string.IsNullOrWhiteSpace(title))
        {
            return title;
        }

        if (chapterPath.StartsWith("pdf:", StringComparison.OrdinalIgnoreCase))
        {
            var pageText = chapterPath.Split(':').LastOrDefault();
            return int.TryParse(pageText, out var page) && page > 0 ? T("第 {0} 页", page) : "PDF";
        }

        var fileName = Path.GetFileNameWithoutExtension(
            chapterPath.Replace('\\', '/'));
        return string.IsNullOrWhiteSpace(fileName) ? T("未指定章节") : fileName;
    }

    private string? GetReadingMaterialCoverPath(ReadingMaterialSource source, string title) =>
        _readingMaterialCoverPaths.GetValueOrDefault(BuildReadingMaterialCoverKey(source, title))
        ?? _readingMaterialCoverPaths
            .Where(pair => pair.Key.StartsWith($"{source}\u001F", StringComparison.OrdinalIgnoreCase))
            .Select(pair => (Title: pair.Key[(pair.Key.IndexOf('\u001F') + 1)..], Path: pair.Value))
            .Where(pair => ReadingMaterialCoverMatcher.AreTitlesRelated(pair.Title, title))
            .OrderByDescending(pair => Math.Min(
                ReadingMaterialCoverMatcher.NormalizeTitle(pair.Title).Length,
                ReadingMaterialCoverMatcher.NormalizeTitle(title).Length))
            .Select(pair => pair.Path)
            .FirstOrDefault();

    private string? GetReadingMaterialCoverPathForGroup(IReadOnlyList<Stage3ReadingMaterialViewModel> items)
    {
        var title = items.FirstOrDefault()?.BookTitleKey;
        if (string.IsNullOrWhiteSpace(title)) return null;
        return GetReadingMaterialCoverPath(ReadingMaterialSource.Local, title);
    }

    private sealed class ReadingMaterialGroupKeyComparer : IEqualityComparer<(ReadingMaterialSource Source, string BookTitle)>
    {
        public bool Equals(
            (ReadingMaterialSource Source, string BookTitle) left,
            (ReadingMaterialSource Source, string BookTitle) right) =>
            left.Source == right.Source
            && string.Equals(left.BookTitle, right.BookTitle, StringComparison.CurrentCultureIgnoreCase);

        public int GetHashCode((ReadingMaterialSource Source, string BookTitle) value) =>
            HashCode.Combine(value.Source, StringComparer.CurrentCultureIgnoreCase.GetHashCode(value.BookTitle));
    }

    private async void RefreshReadingMaterialsButton_Click(object? sender, RoutedEventArgs e)
    {
        await RefreshReadingMaterialsAsync();
    }

    private string GetReadingMaterialsSourceLabel(string source) => source switch
    {
        "local" => T("本地书库"),
        _ => T("全部来源")
    };
}
