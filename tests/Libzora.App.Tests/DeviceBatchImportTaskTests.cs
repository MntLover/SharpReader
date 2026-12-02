using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    public Task DeviceBatchImportKeepsOnlyTheAggregateTask(int bookCount) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var completions = Enumerable.Range(0, bookCount)
            .Select(_ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();
        var service = await PrepareDeviceTaskHistoryExportAsync(scope, bookCount,
            book => completions[int.Parse(Path.GetFileNameWithoutExtension(book.RelativePath))].Task);
        var center = scope.Field<BackgroundTaskCenterService>("_backgroundTasks");
        var previousIds = center.GetSnapshot().Select(task => task.Id).ToHashSet();
        var export = scope.Call<Task>("ExportDeviceBooksToLibraryAsync", (object)scope.Window.DeviceBooks.ToArray());
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Guid? aggregateId = null;
        for (var index = 0; index < bookCount; index++)
        {
            var current = index;
            await Until(() => service.ExportRequests == current + 1);
            var tasks = center.GetSnapshot().Where(task => !previousIds.Contains(task.Id)).ToArray();
            var aggregate = Assert.Single(tasks, task => task.Title == "导出到电脑书库");
            aggregateId ??= aggregate.Id;
            Assert.Equal(aggregateId.Value, aggregate.Id);
            Assert.Equal(BackgroundTaskStatus.Running, aggregate.Status);
            Assert.Equal(100, aggregate.ProgressTotal);
            Assert.Equal(bookCount == 1 ? 2 : 1, tasks.Length);
            Assert.Equal(bookCount == 1 ? 1 : 0, tasks.Count(task => task.Title == "从设备导出书籍"));
            var path = Path.Combine(scope.Paths.Root, $"export-{index}.epub");
            WriteMinimalEpub(path, $"Export {index}");
            completions[index].SetResult(path);
        }

        await export.WaitAsync(TimeSpan.FromSeconds(20));
        await Until(() => center.GetSnapshot().Single(task => task.Id == aggregateId).Status != BackgroundTaskStatus.Running);
        var completedTasks = center.GetSnapshot().Where(task => !previousIds.Contains(task.Id)).ToArray();
        Assert.Equal(bookCount == 1 ? 2 : 1, completedTasks.Length);
        var completed = Assert.Single(completedTasks, task => task.Id == aggregateId);
        Assert.Equal(BackgroundTaskStatus.Succeeded, completed.Status);
        Assert.Equal(100, completed.ProgressCurrent);
        Assert.Contains($"{bookCount} 本书", completed.Stage);
        Assert.Equal(bookCount, scope.Window.ViewModel.Books.Count);
    });

    [Fact]
    public Task DeviceBatchImportReportsFailuresInTheAggregateTask() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var path = Path.Combine(scope.Paths.Root, "successful-export.epub");
        WriteMinimalEpub(path, "Successful export");
        await PrepareDeviceTaskHistoryExportAsync(scope, 2, book => book.RelativePath == "0.epub"
            ? Task.FromException<string>(new IOException("simulated export failure"))
            : Task.FromResult(path));
        var center = scope.Field<BackgroundTaskCenterService>("_backgroundTasks");
        var previousIds = center.GetSnapshot().Select(task => task.Id).ToHashSet();
        var export = scope.Call<Task>("ExportDeviceBooksToLibraryAsync", (object)scope.Window.DeviceBooks.ToArray());
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Get<Control>("MessageOverlay").IsVisible);
        Assert.Contains("simulated export failure", scope.Get<TextBlock>("MessageBodyText").Text);
        scope.Get<Button>("MessageOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await export.WaitAsync(TimeSpan.FromSeconds(20));
        await Until(() => center.GetSnapshot().Any(task => !previousIds.Contains(task.Id)
            && task.Status == BackgroundTaskStatus.Failed));
        var aggregate = Assert.Single(center.GetSnapshot(), task => !previousIds.Contains(task.Id));
        Assert.Equal("导出到电脑书库", aggregate.Title);
        Assert.Contains("成功 1 本，失败 1 本", aggregate.Stage);
        Assert.Single(scope.Window.ViewModel.Books);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task CancelingDeviceBatchImportConfirmationCreatesNoTask(int bookCount) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var service = await PrepareDeviceTaskHistoryExportAsync(scope, bookCount,
            _ => throw new InvalidOperationException("Export must not start before confirmation."));
        var center = scope.Field<BackgroundTaskCenterService>("_backgroundTasks");
        var previousIds = center.GetSnapshot().Select(task => task.Id).ToHashSet();
        var export = scope.Call<Task>("ExportDeviceBooksToLibraryAsync", (object)scope.Window.DeviceBooks.ToArray());
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationCancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await export.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, service.ExportRequests);
        Assert.DoesNotContain(center.GetSnapshot(), task => !previousIds.Contains(task.Id));
    });

    [Fact]
    public Task CancelingDeviceBatchImportFromTaskHistoryStopsTheWholeBatch() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = await PrepareDeviceTaskHistoryExportAsync(scope, 2, _ => pending.Task);
        var center = scope.Field<BackgroundTaskCenterService>("_backgroundTasks");
        var previousIds = center.GetSnapshot().Select(task => task.Id).ToHashSet();
        var export = scope.Call<Task>("ExportDeviceBooksToLibraryAsync", (object)scope.Window.DeviceBooks.ToArray());
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => service.ExportRequests == 1);
        scope.Call("BackgroundTasksButton_Click", null, new RoutedEventArgs());
        await Render();
        var rows = scope.Field<StackPanel>("_backgroundTaskRows");
        var cancel = Assert.Single(rows.GetVisualDescendants().OfType<Button>(),
            button => AutomationProperties.GetName(button) == "取消");
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await export.WaitAsync(TimeSpan.FromSeconds(20));
        await Until(() => center.GetSnapshot().Any(task => !previousIds.Contains(task.Id)
            && task.Status == BackgroundTaskStatus.Canceled));
        var aggregate = Assert.Single(center.GetSnapshot(), task => !previousIds.Contains(task.Id));
        Assert.Equal("导出到电脑书库", aggregate.Title);
        Assert.Equal(BackgroundTaskStatus.Canceled, aggregate.Status);
        Assert.Equal(1, service.ExportRequests);
        Assert.Empty(scope.Window.ViewModel.Books);
        Assert.False(scope.Get<Control>("MessageOverlay").IsVisible);
        Assert.Equal("导出已取消。", scope.Get<TextBlock>("DevicePageStatusText").Text);
        Assert.Null(scope.Field<CancellationTokenSource?>("_deviceBookExportCancellation"));
        Assert.Null(scope.Field<Guid?>("_deviceBookExportTaskId"));
    });

    private static async Task<ReaderService> PrepareDeviceTaskHistoryExportAsync(
        TestWindow scope, int bookCount, Func<KindleBook, Task<string>> exportHandler)
    {
        var device = Reader(scope, "TASK-HISTORY-EXPORT", ReaderDeviceProfiles.Kindle);
        var books = Enumerable.Range(0, bookCount).Select(index => new KindleBook
        {
            RelativePath = $"{index}.epub", Title = $"Export {index}", Format = "epub"
        }).ToArray();
        var service = new ReaderService
        {
            Devices = [device],
            BooksReader = _ => Task.FromResult<IReadOnlyList<KindleBook>>(books),
            ExportHandler = exportHandler
        };
        await UseReaderServiceAsync(scope, service);
        await scope.Call<Task>("RefreshDevicesAsync", false, CancellationToken.None);
        await scope.Field<Task>("_deviceWarmTask");
        return service;
    }
}
