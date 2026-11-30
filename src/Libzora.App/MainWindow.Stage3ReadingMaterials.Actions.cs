using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

/// <summary>
/// Deletion and export actions for collected reading materials.
/// </summary>
public partial class MainWindow
{
    private async void DeleteReadingMaterialsButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = ReadingMaterials.Where(item => item.IsSelected).ToArray();
        await DeleteReadingMaterialsAsync(selected);
    }

    private async Task DeleteReadingMaterialsAsync(Stage3ReadingMaterialViewModel[] selected)
    {
        selected = ExpandReadingMaterialSources(selected);
        if (selected.Any(item => !CanDeleteReadingMaterial(item)))
        {
            SetReadingMaterialsStatus(() => T("所选设备笔记仅支持读取和导出，或来源设备已断开。"));
            return;
        }
        if (selected.Length == 0)
        {
            SetReadingMaterialsStatus(() => T("请先勾选要删除的记录。"));
            return;
        }
        var noteDevice = selected.Any(item => item.Source == ReadingMaterialSource.Device) ? CurrentDevice : null;
        var confirmation = noteDevice?.Profile.SupportsClippings == true
            ? T("确定删除选中的 {0} 条记录吗？Kindle 记录只会从 My Clippings.txt 删除。", selected.Length)
            : T("确定删除选中的 {0} 条记录吗？", selected.Length);
        if (!await ConfirmAsync(T("删除阅读资料"), confirmation)) return;
        if (selected.Any(item => !CanDeleteReadingMaterial(item)))
        {
            SetReadingMaterialsStatus(() => T("所选设备笔记仅支持读取和导出，或来源设备已断开。"));
            return;
        }
        try
        {
            var kindleIds = selected
                .SelectMany(item => new[] { item.KindleClipping?.Id, item.PairedKindleClipping?.Id })
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Cast<string>()
                .ToArray();
            if (kindleIds.Length > 0 && noteDevice is { } device && _kindle is not null)
            {
                await EnsureCurrentDeviceAsync(device);
                await TrackDeviceOperationAsync(() => _kindle.DeleteClippingsAsync(device, kindleIds, _lifetimeCancellation.Token));
                RequestKindleClippingReload(device);
                await PersistDeviceAuxiliaryCacheAsync(device);
            }
            foreach (var item in selected.Where(item => item.LocalAnnotation is not null))
            {
                if (item.LocalAnnotation is { } annotation)
                    await _readerData.DeleteAnnotationAsync(annotation.Id, _lifetimeCancellation.Token);
            }
            foreach (var item in selected.Where(item => item.LocalBookmark is not null))
            {
                if (item.LocalBookmark is { } bookmark)
                    await _readerData.DeleteBookmarkAsync(bookmark.Id, _lifetimeCancellation.Token);
            }
            foreach (var item in selected.Where(item => item.LocalReflection is not null))
            {
                if (item.LocalReflection is { } reflection)
                    await _readerData.DeleteBookReflectionAsync(reflection.BookId, _lifetimeCancellation.Token);
            }
            await RefreshReadingMaterialsAsync();
        }
        catch (Exception exception)
        {
            var errorMessage = exception.Message;
            SetReadingMaterialsStatus(() => T("删除失败：{0}", UiText.Localize(errorMessage)));
        }
    }

    private async void ExportReadingMaterialsMarkdownButton_Click(object? sender, RoutedEventArgs e)
        => await ExportReadingMaterialsAsync(markdown: true);

    private async void ExportReadingMaterialsTextButton_Click(object? sender, RoutedEventArgs e)
        => await ExportReadingMaterialsAsync(markdown: false);

    private async Task ExportReadingMaterialsAsync(bool markdown)
    {
        if (!_readingMaterialsExportMode || _readingMaterialsExportInProgress) return;
        var selected = ReadingMaterials.Where(item => item.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            SetReadingMaterialsStatus(() => T("请先勾选要导出的记录，或点击“全选”。"));
            return;
        }
        var records = ExpandReadingMaterialSources(selected).Select(item => item.ToRecord()).ToArray();
        if (records.Length == 0)
        {
            SetReadingMaterialsStatus(() => T("当前筛选结果没有可导出的记录。"));
            return;
        }
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;
        _readingMaterialsExportInProgress = true;
        UpdateReadingMaterialsActionState();
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("导出阅读资料"),
                SuggestedFileName = T("Libzora-阅读资料-{0}.{1}", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), markdown ? "md" : "txt"),
                FileTypeChoices = [new FilePickerFileType(markdown ? "Markdown" : T("文本"))
                {
                    Patterns = [markdown ? "*.md" : "*.txt"]
                }]
            });
            var path = file?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            await using (var stream = new FileStream(
                             path,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (markdown)
                    await ReadingMaterialsExport.WriteMarkdownAsync(stream, records, _lifetimeCancellation.Token);
                else
                    await ReadingMaterialsExport.WritePlainTextAsync(stream, records, _lifetimeCancellation.Token);
            }
            var exportedCount = records.Length;
            var exportedPath = path;
            SetReadingMaterialsStatus(() => T("已导出 {0} 条记录到 {1}。", exportedCount, exportedPath));
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            var errorMessage = exception.Message;
            SetReadingMaterialsStatus(() => T("导出失败：{0}", UiText.Localize(errorMessage)));
        }
        finally
        {
            _readingMaterialsExportInProgress = false;
            UpdateReadingMaterialsActionState();
        }
    }
}
