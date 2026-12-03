using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Libzora.Core;

namespace Libzora;

/// <summary>Book-level actions reuse library deletion, with explicit permanent reading-data cleanup.</summary>
public partial class MainWindow
{
    private bool _readingMaterialBookDeletionBusy;

    private void SelectReadingMaterialBookRow(Stage3ReadingMaterialGroupViewModel selected)
    {
        foreach (var group in ReadingMaterialGroups) group.IsRowSelected = ReferenceEquals(group, selected);
    }

    private void ReadingMaterialBookRow_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: Stage3ReadingMaterialGroupViewModel group }) return;
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsLeftButtonPressed || properties.IsRightButtonPressed)
            SelectReadingMaterialBookRow(group);
        // Do not consume the event: the toggle, export checkbox and context menu
        // still need their normal pointer gestures.
    }

    private void ReadingMaterialBookGroup_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: Stage3ReadingMaterialGroupViewModel group }) group.IsRowHovered = true;
    }

    private void ReadingMaterialBookGroup_PointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: Stage3ReadingMaterialGroupViewModel group }) group.IsRowHovered = false;
    }

    /// <summary>
    /// Scrolling can move a row out from under a stationary pointer without a
    /// PointerExited event, so drop any stale group hover explicitly. Layout
    /// changes from expand/collapse alter only the extent, not the offset, and
    /// must keep the row highlighted while the pointer is still over it.
    /// </summary>
    private void ReadingMaterialsScroll_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta == default) return;
        foreach (var group in ReadingMaterialGroups) group.IsRowHovered = false;
    }

    /// <summary>
    /// Clears the transient row emphasis when leaving the notes page, so a
    /// context-menu selection or a hovered row cannot return as a stuck
    /// underline.
    /// </summary>
    private void ClearReadingMaterialBookRowSelection()
    {
        foreach (var group in ReadingMaterialGroups)
        {
            group.IsRowSelected = false;
            group.IsRowHovered = false;
        }
    }

    private async void ReadingMaterialBookDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Stage3ReadingMaterialGroupViewModel group })
            await DeleteReadingMaterialBookAsync(group);
    }

    private bool CanStartReadingMaterialBookDeletion() =>
        !_dataRootMigrationInProgress && !_backupImportInProgress && !_s3SyncBusy
        && !_readingDataResetBusy && _bookOpenInProgress == 0 && _readerCloseInProgress == 0
        && _readerDocument is null && !_readerIsPdf
        && !_conversionInProgress && !_automaticReaderFormatGenerationInProgress;

    private async Task DeleteReadingMaterialBookAsync(Stage3ReadingMaterialGroupViewModel group)
    {
        if (_readingMaterialBookDeletionBusy || group.LocalBookId is not { } bookId) return;
        _readingMaterialBookDeletionBusy = true;
        try
        {
            if (!CanStartReadingMaterialBookDeletion()) return;
            var summary = await _library.GetDeletionSummaryAsync(bookId, _lifetimeCancellation.Token);
            var message = T("《{0}》将移入回收站，书籍文件可恢复。", group.BookTitle) + "\n\n"
                + T("将永久删除批注 {0} 条、笔记（含读后思考）{1} 条、书签 {2} 条、阅读进度 {3} 条，共 {4} 条；阅读时长、阅读设置和其他关联数据也会清除。这些数据删除后不可恢复。",
                    summary.Annotations, summary.Notes, summary.Bookmarks, summary.Progress, summary.Total)
                + (group.IsMixedSource ? "\n\n" + T("仅删除这本本地书籍，设备上的书籍和记录不受影响。") : string.Empty);
            if (!await ConfirmCoreAsync(T("删除书籍及阅读数据"), message, T("确认删除"),
                    cancellationToken: _lifetimeCancellation.Token, allowDiagnosticAutoConfirm: false, destructive: true)) return;
            // A sync/reader could have started while the confirmation was open.
            if (!CanStartReadingMaterialBookDeletion()) return;
            await _library.DeleteAsync(bookId, BookDeletionMode.DeleteAllRelatedData, _lifetimeCancellation.Token);
            ClearSelectedBook();
            ClearBookMultiSelection();
            await RefreshLibraryAsync();
            await RefreshReadingMaterialsAsync();
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            var error = UiText.Localize(exception.Message);
            SetReadingMaterialsStatus(() => T("删除失败：{0}", error));
            await ShowMessageAsync(T("无法删除书籍"), error);
        }
        finally { _readingMaterialBookDeletionBusy = false; }
    }
}
