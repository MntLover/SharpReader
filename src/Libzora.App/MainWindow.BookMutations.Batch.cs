using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Multi-selection bar batch actions and the batch metadata editing overlay.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<BookCardViewModel> _batchMetadataTargets = [];

    private async void MergeSelectedBooksIntoSeriesButton_Click(object? sender, RoutedEventArgs e) =>
        await MergeBooksIntoSeriesAsync(GetSelectedCards());

    private void BatchActionsMenuButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor) return;
        var cards = GetSelectedCards();
        if (cards.Count == 0) return;

        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateMenuItem(T("全部标记为待读"), () => SetBooksReadingStatusBatchAsync(cards, LibraryReadingStatus.Unread)));
        flyout.Items.Add(CreateMenuItem(T("全部标记为阅读中"), () => SetBooksReadingStatusBatchAsync(cards, LibraryReadingStatus.Reading)));
        flyout.Items.Add(CreateMenuItem(T("全部标记为已读"), () => SetBooksReadingStatusBatchAsync(cards, LibraryReadingStatus.Finished)));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateMenuItem(T("全部加入收藏"), () => SetBooksFavoriteBatchAsync(cards, true)));
        flyout.Items.Add(CreateMenuItem(T("全部取消收藏"), () => SetBooksFavoriteBatchAsync(cards, false)));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateMenuItem(T("批量编辑元数据…"), () => ShowBatchMetadataOverlayAsync(cards)));
        AttachInstantMenuHover(flyout);
        flyout.ShowAt(anchor);
    }

    private async Task SetBooksReadingStatusBatchAsync(
        IReadOnlyList<BookCardViewModel> cards,
        LibraryReadingStatus status)
    {
        if (cards.Count == 0) return;
        var enteredGate = false;
        try
        {
            await _bookMetadataSaveGate.WaitAsync(_lifetimeCancellation.Token);
            enteredGate = true;
            foreach (var card in cards)
            {
                var book = await _library.GetBookAsync(card.Book.Id, _lifetimeCancellation.Token);
                if (book is null) continue;
                book.ReadingStatus = status;
                await _library.UpdateMetadataAsync(book, _lifetimeCancellation.Token);
                if (status == LibraryReadingStatus.Finished)
                    await _readerData.MarkBookFinishedAsync(book, _lifetimeCancellation.Token);
            }

            await RefreshLibraryAsync();
            var message = T("已将 {0} 本书标记为“{1}”。", cards.Count, GetReadingStatusName(status));
            SetTaskStatus(message);
            ShowSettingsCapsule(message, 2200, success: true);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetTaskStatus(T("批量更新阅读状态失败：{0}", UiText.Localize(exception.Message)));
        }
        finally
        {
            if (enteredGate) _bookMetadataSaveGate.Release();
        }
    }

    private async Task SetBooksFavoriteBatchAsync(
        IReadOnlyList<BookCardViewModel> cards,
        bool isFavorite)
    {
        if (cards.Count == 0) return;
        var enteredGate = false;
        try
        {
            await _bookMetadataSaveGate.WaitAsync(_lifetimeCancellation.Token);
            enteredGate = true;
            foreach (var card in cards)
            {
                var book = await _library.GetBookAsync(card.Book.Id, _lifetimeCancellation.Token);
                if (book is null) continue;
                book.IsFavorite = isFavorite;
                await _library.UpdateMetadataAsync(book, _lifetimeCancellation.Token);
            }

            await RefreshLibraryAsync();
            var message = isFavorite
                ? T("已将 {0} 本书加入收藏。", cards.Count)
                : T("已将 {0} 本书取消收藏。", cards.Count);
            SetTaskStatus(message);
            ShowSettingsCapsule(message, 2200, success: true);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetTaskStatus(T("批量更新收藏状态失败：{0}", UiText.Localize(exception.Message)));
        }
        finally
        {
            if (enteredGate) _bookMetadataSaveGate.Release();
        }
    }

    private Task ShowBatchMetadataOverlayAsync(IReadOnlyList<BookCardViewModel> cards)
    {
        if (cards.Count == 0) return Task.CompletedTask;
        _batchMetadataTargets = cards.ToArray();
        BatchMetadataSummaryText.Text = T("正在编辑 {0} 本书的元数据，留空的字段将保持原值。", cards.Count);
        BatchMetaSeriesBox.Text = CommonNonEmptyValue(cards.Select(c => c.Book.Series)) ?? string.Empty;
        BatchMetaAuthorsBox.Text = CommonNonEmptyValue(cards.Select(c => c.Book.Authors)) ?? string.Empty;
        BatchMetaCategoryBox.Text = CommonNonEmptyValue(cards.Select(c => c.Book.Category)) ?? string.Empty;
        BatchMetaPublisherBox.Text = CommonNonEmptyValue(cards.Select(c => c.Book.Publisher)) ?? string.Empty;
        BatchMetaTagsBox.Text = CommonNonEmptyValue(cards.Select(c => c.Book.Tags)) ?? string.Empty;
        ShowOverlay(BatchMetadataOverlay);
        BatchMetaSeriesBox.Focus();
        return Task.CompletedTask;
    }

    private static string? CommonNonEmptyValue(IEnumerable<string?> values)
    {
        string? common = null;
        foreach (var value in values)
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return null;
            if (common is null) common = trimmed;
            else if (!string.Equals(common, trimmed, StringComparison.Ordinal)) return null;
        }
        return common;
    }

    private void BatchMetadataCancelButton_Click(object? sender, RoutedEventArgs e)
    {
        BatchMetadataOverlay.IsVisible = false;
        _batchMetadataTargets = [];
    }

    private async void BatchMetadataOverlay_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            BatchMetadataCancelButton_Click(sender, e);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ApplyBatchMetadataAsync();
        }
    }

    private async void BatchMetadataApplyButton_Click(object? sender, RoutedEventArgs e) =>
        await ApplyBatchMetadataAsync();

    private async Task ApplyBatchMetadataAsync()
    {
        var targets = _batchMetadataTargets;
        BatchMetadataOverlay.IsVisible = false;
        _batchMetadataTargets = [];
        if (targets.Count == 0) return;

        var series = BatchMetaSeriesBox.Text?.Trim();
        var authors = BatchMetaAuthorsBox.Text?.Trim();
        var category = BatchMetaCategoryBox.Text?.Trim();
        var publisher = BatchMetaPublisherBox.Text?.Trim();
        var tags = BatchMetaTagsBox.Text?.Trim();

        if (string.IsNullOrWhiteSpace(series)
            && string.IsNullOrWhiteSpace(authors)
            && string.IsNullOrWhiteSpace(category)
            && string.IsNullOrWhiteSpace(publisher)
            && string.IsNullOrWhiteSpace(tags))
        {
            SetTaskStatus(T("未填写任何需要修改的字段。"));
            return;
        }

        var enteredGate = false;
        try
        {
            await _bookMetadataSaveGate.WaitAsync(_lifetimeCancellation.Token);
            enteredGate = true;
            var updated = 0;
            foreach (var card in targets)
            {
                var book = await _library.GetBookAsync(card.Book.Id, _lifetimeCancellation.Token);
                if (book is null) continue;
                if (!string.IsNullOrWhiteSpace(series)) book.Series = series;
                if (!string.IsNullOrWhiteSpace(authors)) book.Authors = authors;
                if (!string.IsNullOrWhiteSpace(category)) book.Category = category;
                if (!string.IsNullOrWhiteSpace(publisher)) book.Publisher = publisher;
                if (!string.IsNullOrWhiteSpace(tags)) book.Tags = tags;
                await _library.UpdateMetadataAsync(book, _lifetimeCancellation.Token);
                updated++;
            }

            await RefreshLibraryAsync();
            var message = T("已批量更新 {0} 本书的元数据。", updated);
            SetTaskStatus(message);
            ShowSettingsCapsule(message, 2400, success: true);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetTaskStatus(T("批量编辑元数据失败：{0}", UiText.Localize(exception.Message)));
            await ShowMessageAsync(T("批量编辑元数据"), UiText.Localize(exception.Message));
        }
        finally
        {
            if (enteredGate) _bookMetadataSaveGate.Release();
        }
    }
}
