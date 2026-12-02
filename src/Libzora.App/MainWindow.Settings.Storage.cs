using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

public partial class MainWindow
{
    private StorageUsageSnapshot? _storageUsage;
    private bool _storageUsageBusy;

    private async void StorageUsageRefreshButton_Click(object? sender, RoutedEventArgs e) =>
        await RefreshStorageUsageAsync();

    private async Task RefreshStorageUsageAsync()
    {
        if (_storageUsageBusy) return;
        _storageUsageBusy = true;
        StorageUsageRefreshButton.IsEnabled = false;
        StorageUsageClearButton.IsEnabled = false;
        StorageUsageStatusText.Text = T("正在统计存储占用…");
        try
        {
            _storageUsage = await Task.Run(() => new StorageUsageService(_paths).Measure(_lifetimeCancellation.Token), _lifetimeCancellation.Token);
            RenderStorageUsage();
            StorageUsageStatusText.Text = _storageUsage.IsIncomplete ? T("部分文件无法读取，统计可能不完整。") : string.Empty;
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            StorageUsageStatusText.Text = T("存储统计失败：{0}", UiText.Localize(exception.Message));
        }
        finally
        {
            _storageUsageBusy = false;
            StorageUsageRefreshButton.IsEnabled = true;
            StorageUsageClearButton.IsEnabled = _storageUsage?.ClearableCacheBytes > 0;
        }
    }

    private void RenderStorageUsage()
    {
        if (_storageUsage is not { } snapshot) return;
        StorageUsageTotalText.Text = FormatStorageBytes(snapshot.TotalBytes);
        StorageUsageClearableText.Text = FormatStorageBytes(snapshot.ClearableCacheBytes);
        StorageUsageRows.Children.Clear();
        StorageUsageBar.Children.Clear();
        StorageUsageBar.ColumnDefinitions.Clear();

        foreach (var category in snapshot.Categories.OrderByDescending(item => item.Bytes))
        {
            var (label, color) = category.Key switch
            {
                "books" => ("书籍", "#3B82F6"),
                "dictionaries" => ("词典", "#8B5CF6"),
                "fonts" => ("字体", "#14B8A6"),
                "cache" => ("缓存与封面", "#F59E0B"),
                "backupsTrash" => ("备份与回收站", "#F43F5E"),
                _ => ("数据库与其他", "#9CA3AF")
            };
            var brush = new SolidColorBrush(Color.Parse(color));
            if (category.Bytes > 0)
            {
                var column = StorageUsageBar.ColumnDefinitions.Count;
                StorageUsageBar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(category.Bytes, GridUnitType.Star)));
                var segment = new Border { Background = brush, Margin = new Thickness(0, 0, 2, 0) };
                Grid.SetColumn(segment, column);
                StorageUsageBar.Children.Add(segment);
            }
            var percent = snapshot.TotalBytes == 0 ? 0 : 100d * category.Bytes / snapshot.TotalBytes;
            var percentText = category.Bytes == 0 ? "0%"
                : percent < 0.1 ? "<" + 0.1.ToString("0.0", UiText.CurrentCulture) + "%"
                : percent.ToString("0.0", UiText.CurrentCulture) + "%";
            var details = T("{0} 个文件", category.FileCount) + " · " + percentText;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,Auto"), ColumnSpacing = 8 };
            var marker = new Border { Background = brush, Width = 9, Height = 9, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var title = new TextBlock { Text = T(label) + "  ·  " + details, TextWrapping = TextWrapping.Wrap };
            var size = new TextBlock { Text = FormatStorageBytes(category.Bytes), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            Grid.SetColumn(size, 2);
            row.Children.Add(marker);
            row.Children.Add(title);
            row.Children.Add(size);
            StorageUsageRows.Children.Add(row);
        }
    }

    private static string FormatStorageBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var size = (double)Math.Max(0, bytes);
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return size.ToString(unit == 0 ? "0" : "0.##", UiText.CurrentCulture) + " " + units[unit];
    }

    private bool StorageCleanupIsBusy() =>
        _readerDocument is not null || _readerIsPdf || _bookOpenInProgress > 0 || _readerCloseInProgress != 0
        || _backupBusy || _readingDataResetBusy || _s3SyncBusy
        || BackgroundTasks.GetSnapshot().Any(task => task.Status is BackgroundTaskStatus.Running or BackgroundTaskStatus.Queued);

    private async void StorageUsageClearButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_storageUsageBusy || _storageUsage?.ClearableCacheBytes is not > 0) return;
        if (StorageCleanupIsBusy())
        {
            await ShowMessageAsync(T("请稍候"), T("请先关闭阅读器并等待后台任务完成，再清理缓存。"));
            return;
        }
        if (!await ConfirmAsync(T("清理缓存"), T("确定清理阅读缓存和日志吗？书籍、批注、词典、封面和导入暂存文件不会删除。"),
                T("清理缓存"), allowDiagnosticAutoConfirm: false)) return;
        if (_storageUsageBusy || StorageCleanupIsBusy())
        {
            await ShowMessageAsync(T("请稍候"), T("请先关闭阅读器并等待后台任务完成，再清理缓存。"));
            return;
        }

        _storageUsageBusy = true;
        StorageUsageClearButton.IsEnabled = false;
        StorageUsageRefreshButton.IsEnabled = false;
        StorageUsageStatusText.Text = T("正在清理缓存…");
        var wasEnabled = IsEnabled;
        IsEnabled = false;
        try
        {
            var result = await Task.Run(() =>
            {
                var service = new StorageUsageService(_paths);
                var success = service.ClearCache(_lifetimeCancellation.Token);
                return (success, snapshot: service.Measure(_lifetimeCancellation.Token));
            }, _lifetimeCancellation.Token);
            _storageUsage = result.snapshot;
            RenderStorageUsage();
            StorageUsageStatusText.Text = result.success && !result.snapshot.IsIncomplete
                ? T("已清理缓存") : T("部分缓存无法清理或统计，请稍后重试。");
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            StorageUsageStatusText.Text = T("清理缓存失败：{0}", UiText.Localize(exception.Message));
        }
        finally
        {
            IsEnabled = wasEnabled;
            _storageUsageBusy = false;
            StorageUsageRefreshButton.IsEnabled = true;
            StorageUsageClearButton.IsEnabled = _storageUsage?.ClearableCacheBytes > 0;
        }
    }
}
