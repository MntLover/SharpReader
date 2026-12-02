using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task KindleSyncSummaryShowsCountsAndDetailsKeepDirectionsAndWarnings() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false
        });
        ((Libzora.App)Avalonia.Application.Current!).ApplyLanguage("zh-CN");
        var summaryBook = new KindleAnnotationSyncBookSummary(
            Guid.NewGuid(), "共享书", "共享书", "shared.azw3",
            4, 5, 4, 3, 1, 0, 0, 1, 2,
            [new(KindleSyncDiffDirection.ToComputer, KindleSyncDiffItemKind.Note, "摘录"),
             new(KindleSyncDiffDirection.ToDevice, KindleSyncDiffItemKind.Bookmark, "书签位置")]);
        var preview = new KindleAnnotationSyncPreview(true, "signature", [summaryBook]);
        var plan = new KindleBookSyncPlan(
            [new Book { Id = Guid.NewGuid(), Title = "电脑书" }],
            [new KindleBook { RelativePath = "a.azw3", Title = "设备书甲" },
             new KindleBook { RelativePath = "b.azw3", Title = "设备书乙" }],
            1, 1, 2);
        var summaryMethod = typeof(MainWindow).GetMethod("DescribeKindleFullSyncSummary", BindingFlags.Static | BindingFlags.NonPublic)!;
        var summary = (string)summaryMethod.Invoke(null, [plan, preview, true])!;
        Assert.Equal("3 本书 · 3 个书签 · 4 条批注" + Environment.NewLine + "部分内容不会同步，请查看详细差异。", summary);
        Assert.DoesNotContain("电脑书", summary);
        Assert.DoesNotContain("→", summary);

        var emptyPlan = new KindleBookSyncPlan([], [], 0, 0, 0);
        Assert.Equal("3 个书签 · 4 条批注", (string)summaryMethod.Invoke(null, [emptyPlan, preview with
        {
            Books = [summaryBook with { UnsupportedCount = 0 }]
        }, true])!);
        Assert.Equal("3 本书", (string)summaryMethod.Invoke(null, [plan with
        {
            SkippedLocalBookCount = 0, SkippedDeviceBookCount = 0
        }, null, true])!);
        var bookmarksOnly = preview with
        {
            Books = [summaryBook with { ChangesToComputer = 1, ChangesToDevice = 2, UnsupportedCount = 0 }]
        };
        Assert.Equal("3 个书签", (string)summaryMethod.Invoke(null, [emptyPlan, bookmarksOnly, true])!);
        var annotationsOnly = preview with
        {
            Books = [summaryBook with { BookmarksToComputer = 0, BookmarksToDevice = 0, UnsupportedCount = 0 }]
        };
        Assert.Equal("7 条批注", (string)summaryMethod.Invoke(null, [emptyPlan, annotationsOnly, true])!);
        Assert.Equal("3 本书" + Environment.NewLine + "部分内容不会同步，请查看详细差异。",
            (string)summaryMethod.Invoke(null, [plan, preview with { HasChanges = false }, false])!);
        ((Libzora.App)Avalonia.Application.Current!).ApplyLanguage("en-US");
        Assert.Equal("3 books · 3 bookmarks · 4 annotations" + Environment.NewLine
                     + "Some items will not be synced. See detailed differences.",
            (string)summaryMethod.Invoke(null, [plan, preview, true])!);
        ((Libzora.App)Avalonia.Application.Current!).ApplyLanguage("zh-CN");

        var confirmTask = scope.Call<Task<bool>>("ConfirmAsync",
            "Kindle USB 双向同步", summary, "开始双向同步", CancellationToken.None,
            false, "取消", (Action)(() => scope.Call("ShowKindleSyncDiffDetailsOverlay", preview, plan, false)), null);
        await Render();
        Assert.Equal(summary, scope.Get<TextBlock>("ConfirmationMessageText").Text);
        Capture(scope.Window, "kindle-sync-summary");
        scope.Get<Button>("ConfirmationDetailButton")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.False(scope.Get<Grid>("ConfirmationOverlay").IsVisible);
        Assert.True(scope.Get<Grid>("KindleSyncDiffDetailsOverlay").IsVisible);
        Capture(scope.Window, "kindle-sync-detailed-differences");
        var detailText = scope.Get<StackPanel>("KindleSyncDiffDetailsBooksHost")
            .GetVisualDescendants().OfType<TextBlock>().Select(item => item.Text ?? string.Empty).ToArray();
        Assert.Contains(detailText, text => text.Contains("电脑书"));
        Assert.Contains(detailText, text => text.Contains("设备书甲"));
        Assert.Contains(detailText, text => text.Contains("电脑 → Kindle"));
        Assert.Contains(detailText, text => text.Contains("Kindle → 电脑"));
        Assert.Contains(detailText, text => text.Contains("3 本书的格式暂不支持"));
        Assert.Contains(detailText, text => text.Contains("未检测到设备批注数据库"));
        Assert.Contains("1 项暂不处理", scope.Get<TextBlock>("KindleSyncDiffDetailsSubtitleText").Text);
        scope.Get<Button>("KindleSyncDiffDetailsCloseButton")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(scope.Get<Grid>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationCancelButton")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(await confirmTask);
    });

    [Fact]
    public Task AnnotationWorkIsRecordedAsTaskInsteadOfInlinePanel() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        Assert.Null(scope.Window.FindControl<Border>("KindleAnnotationProgressPanel"));

        var release = new TaskCompletionSource();
        Func<IProgress<KindleAnnotationSyncProgress>, CancellationToken, Task<bool>> operation =
            async (progress, _) =>
            {
                progress.Report(new(KindleAnnotationSyncStage.ProcessingBooks, 1, 2, "规模"));
                await release.Task;
                return true;
            };
        var run = (Task<bool>)typeof(MainWindow)
            .GetMethod("RunKindleAnnotationTaskAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(typeof(bool))
            .Invoke(scope.Window, ["同步 Kindle 批注", false, operation, CancellationToken.None, false, null])!;
        await Render();

        var tasks = (BackgroundTaskCenterService)typeof(MainWindow)
            .GetProperty("BackgroundTasks", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(scope.Window)!;
        var running = Assert.Single(tasks.GetSnapshot(), task => task.Title == "同步 Kindle 批注");
        Assert.Equal(BackgroundTaskStatus.Running, running.Status);
        Assert.Contains("规模", running.Stage);
        Assert.Equal(1, running.ProgressCurrent);
        Assert.Equal(2, running.ProgressTotal);
        // Device writes must not offer a cancel action midway.
        Assert.Contains(running.Id, scope.Field<HashSet<Guid>>("_displayOnlyTaskIds"));

        release.SetResult();
        Assert.True(await run);
        await Render();
        Assert.Equal(BackgroundTaskStatus.Succeeded,
            Assert.Single(tasks.GetSnapshot(), task => task.Id == running.Id).Status);
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task KindleSyncHeaderIconsDoNotOverlapWrappedTitleAndPercent(string language) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1024;
        ((Libzora.App)Avalonia.Application.Current!).ApplyLanguage(language);
        scope.Call("ShowKindleSyncBlockingOverlay",
            (Func<string>)(() => UiText.Get("正在检查 Kindle 双向同步差异")),
            (Func<string>)(() => UiText.Get("正在比对书籍、书签、划线与批注…")),
            7d, null, true, true);
        await Render();
        var title = scope.Get<TextBlock>("KindleSyncProgressTitleText");
        var percent = scope.Get<TextBlock>("KindleSyncProgressPercentText");
        var actions = scope.Get<StackPanel>("KindleSyncProgressActionsRow");
        foreach (var control in new Control[] { title, percent, actions }) AssertWithinWindow(control, scope.Window);
        var titlePoint = title.TranslatePoint(default, scope.Window)!.Value;
        var percentPoint = percent.TranslatePoint(default, scope.Window)!.Value;
        var actionsPoint = actions.TranslatePoint(default, scope.Window)!.Value;
        Assert.True(titlePoint.X + title.Bounds.Width < percentPoint.X);
        Assert.True(percentPoint.X + percent.Bounds.Width < actionsPoint.X);
        Assert.True(actionsPoint.Y + actions.Bounds.Height
            < scope.Get<ProgressBar>("KindleSyncProgressBar").TranslatePoint(default, scope.Window)!.Value.Y);
        Capture(scope.Window, $"{language}-kindle-sync-wrapped-header-icons");

        scope.Call("ShowKindleSyncBlockingOverlay", "Title", "Stage", 7d, "Hint", false, false);
        await Render();
        Assert.False(actions.IsVisible);
        Assert.False(scope.Get<Button>("KindleSyncProgressMinimizeButton").IsVisible);
        Assert.False(scope.Get<Button>("KindleSyncProgressCancelButton").IsVisible);
        scope.Call("HideKindleSyncBlockingOverlay");
    });

    [Fact]
    public Task KindleFullSyncOverlaySupportsMinimizeToTaskHistoryRestoreAndCancel() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Set("_kindleFullSyncBusy", true);
        using var syncCancellation = new CancellationTokenSource();
        scope.Set("_kindleFullSyncCancellation", syncCancellation);
        var overlay = scope.Get<Grid>("KindleSyncProgressOverlay");
        var minimize = scope.Get<Button>("KindleSyncProgressMinimizeButton");
        var cancel = scope.Get<Button>("KindleSyncProgressCancelButton");

        var gate = new TaskCompletionSource();
        var tracked = scope.Call<Task>("RunKindleFullSyncTrackedTaskAsync", syncCancellation.Token,
            (Func<CancellationToken, Task>)(async _ => await gate.Task));
        scope.Call("ShowKindleSyncBlockingOverlay",
            "正在双向同步 Kindle", "正在发送书籍…", 14d, "提示", true, true);
        await Render();

        Assert.True(overlay.IsVisible);
        Assert.True(minimize.IsVisible);
        Assert.True(cancel.IsVisible);
        Assert.True(cancel.IsEnabled);
        Assert.NotNull(minimize.ContentTemplate);
        Assert.NotNull(cancel.ContentTemplate);
        Assert.Single(minimize.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Single(cancel.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Equal("最小化", Avalonia.Automation.AutomationProperties.GetName(minimize));
        Assert.Equal("取消", Avalonia.Automation.AutomationProperties.GetName(cancel));
        var header = scope.Get<Grid>("KindleSyncProgressHeader");
        var actions = scope.Get<StackPanel>("KindleSyncProgressActionsRow");
        Assert.Same(header, actions.Parent);
        Assert.Equal(2, Grid.GetColumn(actions));
        var actionsPoint = actions.TranslatePoint(default, scope.Window)!.Value;
        var headerPoint = header.TranslatePoint(default, scope.Window)!.Value;
        Assert.InRange(Math.Abs(actionsPoint.X + actions.Bounds.Width - headerPoint.X - header.Bounds.Width), 0, 1);
        Assert.True(actionsPoint.Y + actions.Bounds.Height
            < scope.Get<ProgressBar>("KindleSyncProgressBar").TranslatePoint(default, scope.Window)!.Value.Y);
        Capture(scope.Window, "kindle-sync-progress-header-icons");

        minimize.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.False(overlay.IsVisible);
        Assert.True(scope.Field<bool>("_kindleFullSyncMinimized"));
        Assert.True(scope.Get<Button>("AllBooksButton").IsEnabled);

        scope.Call("UpdateKindleSyncBlockingOverlay", "正在发送下一本…", 42d);
        scope.Call("RestoreMinimizedKindleSyncOverlay");
        await Render();
        Assert.True(overlay.IsVisible);
        Assert.False(scope.Field<bool>("_kindleFullSyncMinimized"));
        Assert.Equal("正在发送下一本…", scope.Get<TextBlock>("KindleSyncProgressStageText").Text);
        Assert.Equal("42%", scope.Get<TextBlock>("KindleSyncProgressPercentText").Text);

        scope.Call("SetKindleSyncCancelEnabled", false);
        Assert.False(cancel.IsEnabled);
        cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(syncCancellation.IsCancellationRequested);
        scope.Call("SetKindleSyncCancelEnabled", true);
        Assert.True(cancel.IsEnabled);

        cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.True(syncCancellation.IsCancellationRequested);

        gate.TrySetCanceled(syncCancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tracked);
        await Render();
        var center = scope.Field<BackgroundTaskCenterService>("_backgroundTasks");
        var canceledTask = Assert.Single(center!.GetSnapshot());
        Assert.Equal(BackgroundTaskStatus.Canceled, canceledTask.Status);
        Assert.Null(canceledTask.Stage);
        scope.Call("RefreshBackgroundTaskRows");
        await Render();
        var rowTexts = scope.Field<StackPanel>("_backgroundTaskRows")
            .GetVisualDescendants().OfType<TextBlock>().Select(item => item.Text ?? string.Empty).ToArray();
        Assert.Contains(rowTexts, text => text.Contains("已取消"));
        Assert.DoesNotContain(rowTexts, text => text.Contains("正在取消双向同步"));

        // Selected item border in Kindle backup picker uses thin 1px border.
        var backups = new[]
        {
            new KindleAnnotationBackupEntry("local.db", "system/ksdk/db", new string('a', 64), DateTimeOffset.UtcNow, "Kindle", 1024, null, "pre-sync")
        };
        var pickTask = scope.Call<Task<KindleAnnotationBackupEntry?>>("PickKindleBackupAsync", (IReadOnlyList<KindleAnnotationBackupEntry>)backups);
        await Render();
        var list = scope.Get<ListBox>("KindleBackupPickerList");
        var selectedItem = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
        Assert.Equal(new Avalonia.Thickness(1), selectedItem.BorderThickness);
        scope.Get<Button>("KindleBackupPickerCancelButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Null(await pickTask);
    });

    [Fact]
    public Task AncillaryClippingTaskDoesNotReplaceMinimizedFullSyncTaskOrProgress() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Set("_kindleFullSyncBusy", true);
        using var syncCancellation = new CancellationTokenSource();
        scope.Set("_kindleFullSyncCancellation", syncCancellation);
        scope.Call("ShowKindleSyncBlockingOverlay", "正在双向同步 Kindle", "完整同步进度", 42d, "提示", true, true);
        var fullRelease = new TaskCompletionSource();
        var full = scope.Call<Task>("RunKindleFullSyncTrackedTaskAsync", syncCancellation.Token,
            (Func<CancellationToken, Task>)(_ => fullRelease.Task));
        var fullId = scope.Field<Guid?>("_kindleFullSyncTaskId");
        scope.Call("KindleSyncProgressMinimizeButton_Click", null, new Avalonia.Interactivity.RoutedEventArgs());
        var readRelease = new TaskCompletionSource();
        var read = (Task<bool>)typeof(MainWindow)
            .GetMethod("RunKindleAnnotationTaskAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(typeof(bool))
            .Invoke(scope.Window, ["读取 Kindle 划线原文", true,
                (Func<IProgress<KindleAnnotationSyncProgress>, CancellationToken, Task<bool>>)(async (progress, _) =>
                {
                    progress.Report(new(KindleAnnotationSyncStage.ReadingBook, 99, 100, "其他书籍"));
                    await readRelease.Task;
                    return true;
                }), CancellationToken.None, false, null])!;
        await Render();
        Assert.Equal(fullId, scope.Field<Guid?>("_kindleFullSyncTaskId"));
        Assert.Equal("完整同步进度", scope.Field<Func<string>>("_kindleSyncOverlayStageFactory")?.Invoke());
        Assert.Equal(42d, scope.Field<double?>("_kindleSyncOverlayPercent"));
        readRelease.SetResult();
        Assert.True(await read);
        fullRelease.SetResult();
        await full;
    });

    [Fact]
    public Task FullSyncBlocksUnrelatedDeviceOperationsButAllowsOwnedReads() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Set("_kindleFullSyncBusy", true);
        var called = false;
        Func<Task> action = () => { called = true; return Task.CompletedTask; };
        await scope.Call<Task>("TrackDeviceOperationAsync", action, false);
        Assert.False(called);
        await scope.Call<Task>("TrackDeviceOperationAsync", action, true);
        Assert.True(called);
    });

    [Fact]
    public Task ConfirmSyncShowsDetailedPerBookDiffOverlayAndMapsBookProgress() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var details = new[]
        {
            new KindleAnnotationSyncDiffDetail(KindleSyncDiffDirection.ToComputer, KindleSyncDiffItemKind.Note, "Quote excerpt", "Device note"),
            new KindleAnnotationSyncDiffDetail(KindleSyncDiffDirection.ToDevice, KindleSyncDiffItemKind.Bookmark, "Chapter 3 bookmark")
        };
        var preview = new KindleAnnotationSyncPreview(
            true,
            "sig",
            [
                new KindleAnnotationSyncBookSummary(
                    Guid.NewGuid(), "Scale", "Scale", "documents/scale.azw3",
                    1, 2, 1, 1, 0, 1, 0, 0, 1, details)
            ],
            ComparedBookCount: 1,
            SkippedBookCount: 0);
        var bookPlan = new KindleBookSyncPlan(
            [new Book { Id = Guid.NewGuid(), Title = "New Computer Book" }],
            [new KindleBook { RelativePath = "documents/from-kindle.azw3", Title = "New Kindle Book", Format = "azw3" }],
            SharedBookCount: 1,
            SkippedLocalBookCount: 0,
            SkippedDeviceBookCount: 0);

        var confirmTask = (Task<bool>)typeof(MainWindow)
            .GetMethod("ConfirmAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(scope.Window,
            [
                "发现 Kindle 批注差异",
                "摘要",
                "立即同步",
                CancellationToken.None,
                false,
                "稍后",
                (Action)(() => scope.Call("ShowKindleSyncDiffDetailsOverlay", preview, bookPlan, true)),
                null
            ])!;
        await Render();

        var detailButton = scope.Get<Button>("ConfirmationDetailButton");
        Assert.True(detailButton.IsVisible);
        detailButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Render();

        var detailsOverlay = scope.Get<Grid>("KindleSyncDiffDetailsOverlay");
        var booksHost = scope.Get<StackPanel>("KindleSyncDiffDetailsBooksHost");
        Assert.True(detailsOverlay.IsVisible);
        Assert.False(scope.Get<Grid>("ConfirmationOverlay").IsVisible);
        Assert.True(scope.Call<bool>("HasBlockingOverlayVisible"));
        Assert.Same(scope.Get<Grid>("ConfirmationOverlay").Parent, detailsOverlay.Parent);
        Assert.Same(detailsOverlay.Parent, scope.Get<Grid>("KindleSyncProgressOverlay").Parent);
        Assert.Equal(3, booksHost.Children.Count);
        var scaleCard = booksHost.Children.OfType<Border>().Last();
        var itemBorders = ((StackPanel)scaleCard.Child!).Children.OfType<Border>().ToArray();
        Assert.Equal(2, itemBorders.Length);
        var expectedRowBrush = Assert.IsType<Avalonia.Media.SolidColorBrush>(AppAppearanceResources.GetBrush("SoftHoverBrush"));
        foreach (var itemBorder in itemBorders)
        {
            var actualBrush = Assert.IsType<Avalonia.Media.SolidColorBrush>(itemBorder.Background);
            Assert.Equal(expectedRowBrush.Color, actualBrush.Color);
            Assert.NotEqual(Avalonia.Media.Colors.Black, actualBrush.Color);
        }

        var stats = ((StackPanel)scaleCard.Child!).Children.OfType<TextBlock>().Select(item => item.Text ?? string.Empty);
        Assert.Contains(stats, text => text.Contains("书签：电脑 1 个，Kindle 0 个"));
        scope.Call("MainWindow_GlobalKeyDown", null, new KeyEventArgs { Key = Key.Escape });
        await Render();
        Assert.False(detailsOverlay.IsVisible);
        Assert.True(scope.Get<Grid>("ConfirmationOverlay").IsVisible);
        Assert.False(confirmTask.IsCompleted);
        detailButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        scope.Get<Button>("KindleSyncDiffDetailsCloseButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        scope.Get<Button>("ConfirmationCancelButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(await confirmTask);

        // ReadingBook scales within overall book progress instead of 0-100% per book.
        scope.Call("ShowKindleSyncBlockingOverlay",
            "正在检查 Kindle 双向同步差异", "正在检查书籍批注", 0d, "提示", true, true);
        var release = new TaskCompletionSource();
        var run = (Task<bool>)typeof(MainWindow)
            .GetMethod("RunKindleAnnotationTaskAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(typeof(bool))
            .Invoke(scope.Window,
            [
                "检查 Kindle 书签与批注差异",
                true,
                (Func<IProgress<KindleAnnotationSyncProgress>, CancellationToken, Task<bool>>)(async (progress, _) =>
                {
                    progress.Report(new(KindleAnnotationSyncStage.ProcessingBooks, 2, 10, "Book 3"));
                    await Render();
                    progress.Report(new(KindleAnnotationSyncStage.ReadingBook, 50, 100, "Book 3"));
                    await release.Task;
                    return true;
                }),
                CancellationToken.None,
                false,
                null
            ])!;
        await Until(() => scope.Get<TextBlock>("KindleSyncProgressPercentText").Text == "25%");
        Assert.Contains("3/10", scope.Get<TextBlock>("KindleSyncProgressStageText").Text);
        release.SetResult();
        Assert.True(await run);
    });
}
