using System.Runtime.ExceptionServices;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

/// <summary>
/// Unified USB bidirectional sync between the computer library and a connected
/// Kindle device: books, bookmarks, highlights, and notes.
/// </summary>
public partial class MainWindow
{
    private bool _kindleFullSyncBusy;
    private CancellationTokenSource? _kindleFullSyncCancellation;
    private BackgroundTaskContext? _kindleFullSyncTaskContext;
    private Guid? _kindleFullSyncTaskId;
    private bool _kindleFullSyncMinimized;
    private bool _kindleFullSyncCancelAllowed;
    private bool _kindleFullSyncWriteLocked;
    private Func<string>? _kindleSyncOverlayTitleFactory;
    private Func<string>? _kindleSyncOverlayStageFactory;
    private Func<string>? _kindleSyncOverlayHintFactory;
    private double? _kindleSyncOverlayPercent;
    private TaskCompletionSource<KindleAnnotationBackupEntry?>? _kindleBackupPickerCompletion;
    private IReadOnlyList<KindleAnnotationBackupEntry> _kindleBackupPickerEntries = [];

    private Task<KindleAnnotationBackupEntry?> PickKindleBackupAsync(IReadOnlyList<KindleAnnotationBackupEntry> backups)
    {
        if (_kindleBackupPickerCompletion is not null || KindleBackupPickerOverlay is null)
            return Task.FromResult<KindleAnnotationBackupEntry?>(null);

        _kindleBackupPickerEntries = backups;
        KindleBackupPickerTitleText.Text = T("选择要回退的 Kindle 备份");
        KindleBackupPickerSubtitleText.Text = T(
            "最多保留最近 {0} 份自动备份。回退前会先自动备份 Kindle 当前数据库，请保持 Kindle 解锁且不要操作设备。",
            KindleAnnotationBackupStore.MaxRetainedBackups);
        KindleBackupPickerConfirmButton.Content = T("确认回退");
        KindleBackupPickerList.ItemsSource = backups.Select((item, index) =>
        {
            var reason = item.Reason == "pre-restore" ? T("回退前自动备份") : T("同步写入前自动备份");
            var hash = string.IsNullOrWhiteSpace(item.Sha256)
                ? T("旧版备份")
                : item.Sha256[..Math.Min(12, item.Sha256.Length)];
            var sizeKb = Math.Max(1, (long)Math.Round(item.FileSizeBytes / 1024d));
            var tag = index == 0 ? T(" [最新]") : string.Empty;
            return $"{item.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}{tag} · {reason}\n{sizeKb:N0} KB · SHA-256: {hash}";
        }).ToArray();
        KindleBackupPickerList.SelectedIndex = backups.Count > 0 ? 0 : -1;
        KindleBackupPickerOverlay.IsVisible = true;

        _kindleBackupPickerCompletion = new TaskCompletionSource<KindleAnnotationBackupEntry?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        return _kindleBackupPickerCompletion.Task;
    }

    private void KindleBackupPickerCancelButton_Click(object? sender, RoutedEventArgs e)
    {
        if (KindleBackupPickerOverlay is not null) KindleBackupPickerOverlay.IsVisible = false;
        var completion = _kindleBackupPickerCompletion;
        _kindleBackupPickerCompletion = null;
        _kindleBackupPickerEntries = [];
        completion?.TrySetResult(null);
    }

    private void KindleBackupPickerConfirmButton_Click(object? sender, RoutedEventArgs e)
    {
        var index = KindleBackupPickerList?.SelectedIndex ?? -1;
        var selected = index >= 0 && index < _kindleBackupPickerEntries.Count
            ? _kindleBackupPickerEntries[index]
            : null;
        if (KindleBackupPickerOverlay is not null) KindleBackupPickerOverlay.IsVisible = false;
        var completion = _kindleBackupPickerCompletion;
        _kindleBackupPickerCompletion = null;
        _kindleBackupPickerEntries = [];
        completion?.TrySetResult(selected);
    }

    private void ShowKindleSyncBlockingOverlay(
        Func<string> titleFactory,
        Func<string> stageFactory,
        double? percent = null,
        Func<string>? hintFactory = null,
        bool allowMinimize = false,
        bool allowCancel = false)
    {
        if (KindleSyncProgressOverlay is null) return;
        _kindleSyncOverlayTitleFactory = titleFactory;
        _kindleSyncOverlayStageFactory = stageFactory;
        _kindleSyncOverlayHintFactory = hintFactory
            ?? (() => T("同步期间已锁定操作，请保持 Kindle 解锁且不要操作设备或断开数据线。"));
        _kindleSyncOverlayPercent = percent;
        _kindleFullSyncMinimized = false;
        _kindleFullSyncCancelAllowed = allowCancel;
        _kindleFullSyncWriteLocked = false;

        ApplyKindleSyncOverlayContent(allowMinimize, allowCancel);
        KindleSyncProgressOverlay.IsVisible = true;
        SetTransferNavigationEnabled(false);
    }

    private void ShowKindleSyncBlockingOverlay(
        string title,
        string stage,
        double? percent = null,
        string? hint = null,
        bool allowMinimize = false,
        bool allowCancel = false) =>
        ShowKindleSyncBlockingOverlay(
            () => title,
            () => stage,
            percent,
            hint is null ? null : () => hint,
            allowMinimize,
            allowCancel);

    private void ApplyKindleSyncOverlayContent(bool allowMinimize, bool allowCancel)
    {
        if (KindleSyncProgressOverlay is null) return;
        SetLocalizedStatusText(KindleSyncProgressTitleText, _kindleSyncOverlayTitleFactory);
        SetLocalizedStatusText(KindleSyncProgressStageText, _kindleSyncOverlayStageFactory);
        SetLocalizedStatusText(KindleSyncProgressHintText, _kindleSyncOverlayHintFactory);
        ApplyKindleSyncProgressMeter(_kindleSyncOverlayPercent);
        if (KindleSyncProgressActionsRow is not null)
            KindleSyncProgressActionsRow.IsVisible = allowMinimize || allowCancel;
        if (KindleSyncProgressMinimizeButton is not null)
            KindleSyncProgressMinimizeButton.IsVisible = allowMinimize;
        if (KindleSyncProgressCancelButton is not null)
        {
            KindleSyncProgressCancelButton.IsVisible = allowCancel;
            KindleSyncProgressCancelButton.IsEnabled = allowCancel
                && !_kindleFullSyncWriteLocked
                && !(_kindleFullSyncCancellation?.IsCancellationRequested ?? false);
        }
    }

    private void ApplyKindleSyncProgressMeter(double? percent)
    {
        if (KindleSyncProgressOverlay is null) return;
        if (percent is { } value)
        {
            var clamped = Math.Clamp(value, 0d, 100d);
            KindleSyncProgressBar.IsIndeterminate = false;
            KindleSyncProgressBar.Value = clamped;
            KindleSyncProgressPercentText.Text = $"{Math.Round(clamped):0}%";
        }
        else
        {
            KindleSyncProgressBar.IsIndeterminate = true;
            KindleSyncProgressBar.Value = 0;
            KindleSyncProgressPercentText.Text = string.Empty;
        }
    }

    private void UpdateKindleSyncBlockingOverlay(Func<string> stageFactory, double? percent = null)
    {
        _kindleSyncOverlayStageFactory = stageFactory;
        _kindleSyncOverlayPercent = percent;
        if (_kindleFullSyncTaskContext is { } taskContext)
        {
            var current = percent is { } value ? (int?)Math.Clamp((int)Math.Round(value), 0, 100) : null;
            taskContext.ReportLocalizedProgress(stageFactory, current, current.HasValue ? 100 : null);
        }
        if (KindleSyncProgressOverlay is null || !KindleSyncProgressOverlay.IsVisible) return;
        SetLocalizedStatusText(KindleSyncProgressStageText, stageFactory);
        ApplyKindleSyncProgressMeter(percent);
    }

    private void UpdateKindleSyncBlockingOverlay(string stage, double? percent = null) =>
        UpdateKindleSyncBlockingOverlay(() => stage, percent);

    private void HideKindleSyncBlockingOverlay()
    {
        _kindleFullSyncMinimized = false;
        _kindleFullSyncCancelAllowed = false;
        _kindleFullSyncWriteLocked = false;
        if (KindleSyncProgressOverlay is not null)
        {
            SetLocalizedStatusText(KindleSyncProgressTitleText, null);
            SetLocalizedStatusText(KindleSyncProgressStageText, null);
            SetLocalizedStatusText(KindleSyncProgressHintText, null);
            KindleSyncProgressOverlay.IsVisible = false;
            KindleSyncProgressBar.IsIndeterminate = false;
            KindleSyncProgressBar.Value = 0;
            KindleSyncProgressPercentText.Text = string.Empty;
            if (KindleSyncProgressActionsRow is not null)
                KindleSyncProgressActionsRow.IsVisible = false;
        }
        _kindleSyncOverlayTitleFactory = null;
        _kindleSyncOverlayStageFactory = null;
        _kindleSyncOverlayHintFactory = null;
        if (!_isTransferring)
            SetTransferNavigationEnabled(true);
    }

    private void SetKindleSyncCancelEnabled(bool enabled)
    {
        _kindleFullSyncCancelAllowed = enabled;
        _kindleFullSyncWriteLocked = !enabled;
        if (KindleSyncProgressCancelButton is not null)
            KindleSyncProgressCancelButton.IsEnabled = enabled
                && !(_kindleFullSyncCancellation?.IsCancellationRequested ?? false);
        RefreshBackgroundTaskRows();
    }

    private void KindleSyncProgressMinimizeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!_kindleFullSyncBusy) return;
        _kindleFullSyncMinimized = true;
        if (KindleSyncProgressOverlay is not null)
            KindleSyncProgressOverlay.IsVisible = false;
        if (!_isTransferring)
            SetTransferNavigationEnabled(true);
        ShowBackgroundTaskFlyout(autoOpened: true);
    }

    private void RestoreMinimizedKindleSyncOverlay()
    {
        if (!_kindleFullSyncBusy || KindleSyncProgressOverlay is null) return;
        _kindleFullSyncMinimized = false;
        ApplyKindleSyncOverlayContent(allowMinimize: true, allowCancel: _kindleFullSyncCancelAllowed || _kindleFullSyncWriteLocked);
        KindleSyncProgressOverlay.IsVisible = true;
        SetTransferNavigationEnabled(false);
    }

    private void CancelKindleFullSync()
    {
        if (_kindleFullSyncWriteLocked || _kindleFullSyncCancellation is not { } cts) return;
        if (KindleSyncProgressCancelButton is not null)
            KindleSyncProgressCancelButton.IsEnabled = false;
        UpdateKindleSyncBlockingOverlay(() => T("正在取消双向同步…"), _kindleSyncOverlayPercent);
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
        RefreshBackgroundTaskRows();
    }

    private void KindleSyncProgressCancelButton_Click(object? sender, RoutedEventArgs e) =>
        CancelKindleFullSync();

    private void UpdateKindleFullSyncButtonState()
    {
        if (SyncKindleFullButton is null) return;
        var isKindle = CurrentDevice is { Profile.Family: ReaderDeviceFamily.Kindle } && _kindle is not null;
        var canOperate = isKindle
            && !_kindleFullSyncBusy
            && !_kindleAnnotationSyncPromptBusy
            && !_isTransferring
            && _deviceBooksLoaded
            && !_deviceBooksShowingCache
            && !_deviceBookScanFailed
            && !HasActiveDeviceOperations;
        SyncKindleFullButton.IsVisible = isKindle;
        SyncKindleFullButton.IsEnabled = canOperate;
        if (RestoreKindleBackupButton is not null)
        {
            RestoreKindleBackupButton.IsVisible = isKindle;
            RestoreKindleBackupButton.IsEnabled = canOperate;
        }
    }

    private async void RestoreKindleBackupButton_Click(object? sender, RoutedEventArgs e)
    {
        if (CurrentDevice is not { Profile.Family: ReaderDeviceFamily.Kindle } device || _kindle is null) return;
        await RunKindleBackupRestoreAsync(device);
    }

    private async Task RunKindleBackupRestoreAsync(KindleDevice device)
    {
        if (_kindle is null
            || _kindleFullSyncBusy
            || _kindleAnnotationSyncPromptBusy
            || _isTransferring
            || !IsCurrentDevice(device))
            return;

        var backups = KindleAnnotationBackupStore.ListBackups(_paths, device);
        if (backups.Count == 0)
        {
            Func<string> emptyMessageFactory = () => T("当前 Kindle 还没有可用的自动备份。每次同步写入 Kindle 前都会自动创建本机和设备双备份。");
            var emptyMessage = emptyMessageFactory();
            SetLocalizedStatusText(DevicePageStatusText, emptyMessageFactory);
            await ShowMessageAsync(T("回退 Kindle 批注备份"), emptyMessage);
            return;
        }

        var target = await PickKindleBackupAsync(backups);
        if (target is null || !IsCurrentDevice(device)) return;

        _kindleFullSyncBusy = true;
        UpdateKindleFullSyncButtonState();
        UpdateKindleAnnotationSyncButtonVisibility();
        try
        {
            ShowKindleSyncBlockingOverlay(
                () => T("正在回退 Kindle 批注备份"),
                () => T("正在校验备份并备份当前 Kindle 数据库…"),
                hintFactory: () => T("回退期间已锁定操作，请保持 Kindle 解锁且不要操作设备或断开数据线。"));
            KindleAnnotationRestoreResult? result = null;
            await TrackDeviceOperationAsync(async () =>
                result = await RunKindleAnnotationTaskAsync(
                    T("回退 Kindle 批注备份"),
                    cancellable: false,
                    (progress, _) => Task.Run(() => _kindle.RestoreAnnotationDatabaseAsync(
                        device, target, _lifetimeCancellation.Token, progress),
                        _lifetimeCancellation.Token),
                    _lifetimeCancellation.Token, isFullSyncTask: true,
                        localizedTitleFactory: () => T("回退 Kindle 批注备份")), allowDuringKindleFullSync: true);
            HideKindleSyncBlockingOverlay();
            if (result is not { } restoredResult || _lifetimeCancellation.IsCancellationRequested) return;

            await RefreshAfterKindleAnnotationSyncAsync(device);
            string BuildSuccessMessage()
            {
                var text = T("已成功回退 Kindle 批注与书签数据库（SHA-256：{0}）。", restoredResult.RestoredSha256[..12]);
                if (!string.IsNullOrWhiteSpace(restoredResult.PreRestoreLocalBackupPath))
                    text += Environment.NewLine + T("回退前备份：{0}", restoredResult.PreRestoreLocalBackupPath);
                if (device.Transport != KindleTransport.MassStorage)
                    text += Environment.NewLine + T("如果 Kindle 上暂未立即生效，请断开连接后重启 Kindle 再查看。");
                return text;
            }
            var message = BuildSuccessMessage();
            SetLocalizedStatusText(DevicePageStatusText,
                () => BuildSuccessMessage().ReplaceLineEndings(" · "));
            await ShowMessageAsync(T("回退完成"), message);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            HideKindleSyncBlockingOverlay();
            var errorMessage = exception.Message;
            Func<string> messageFactory = () => T("回退 Kindle 批注备份失败：{0}", UiText.Localize(errorMessage));
            var message = messageFactory();
            SetLocalizedStatusText(DevicePageStatusText, messageFactory);
            await ShowMessageAsync(T("回退失败"), message);
        }
        finally
        {
            HideKindleSyncBlockingOverlay();
            _kindleFullSyncTaskId = null;
            _kindleFullSyncBusy = false;
            UpdateKindleFullSyncButtonState();
            UpdateKindleAnnotationSyncButtonVisibility();
        }
    }

    private async void SyncKindleFullButton_Click(object? sender, RoutedEventArgs e)
    {
        if (CurrentDevice is not { Profile.Family: ReaderDeviceFamily.Kindle } device || _kindle is null) return;
        await RunKindleFullSyncAsync(device);
    }

    private async Task RunKindleFullSyncAsync(KindleDevice device)
    {
        if (_kindle is null
            || _kindleFullSyncBusy
            || _kindleAnnotationSyncPromptBusy
            || _isTransferring
            || !IsCurrentDevice(device))
            return;
        if (!_deviceBooksLoaded || _deviceBooksShowingCache || _deviceBookScanFailed || HasActiveDeviceOperations)
        {
            SetLocalizedStatusText(DevicePageStatusText,
                () => T("请先完成 Kindle 书籍扫描，并等待其他设备任务结束后再执行双向同步。"));
            return;
        }

        _kindleFullSyncBusy = true;
        UpdateKindleFullSyncButtonState();
        UpdateKindleAnnotationSyncButtonVisibility();
        using var syncCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
        _kindleFullSyncCancellation = syncCancellation;
        var syncToken = syncCancellation.Token;
        var booksSent = 0;
        var booksImported = 0;
        var bookChangesAttempted = false;
        var annotationChangesAttempted = false;
        KindleAnnotationSyncResult? annotationResult = null;
        try
        {
            SetLocalizedStatusText(DevicePageStatusText,
                () => T("正在分析电脑书库与 Kindle 的书籍、书签、划线与批注差异…"));
            ShowKindleSyncBlockingOverlay(
                () => T("正在检查 Kindle 双向同步差异"),
                () => T("正在比对书籍、书签、划线与批注…"),
                hintFactory: () => T("正在读取设备数据，请稍候，期间请保持 Kindle 解锁。"),
                allowMinimize: true,
                allowCancel: true);
            var localBooks = await _library.SearchAsync(cancellationToken: syncToken);
            var deviceBooks = DeviceBooks.Select(card => card.Book).ToArray();
            var bookPlan = KindleBookSyncPlanner.Plan(localBooks, deviceBooks, device.Profile);

            KindleAnnotationSyncPreview? annotationPreview = null;
            var annotationSyncSupported = true;
            try
            {
                await TrackDeviceOperationAsync(async () =>
                    annotationPreview = await RunKindleAnnotationTaskAsync(
                        T("检查 Kindle 书签与批注差异"),
                        cancellable: true,
                        (progress, token) => Task.Run(() => _kindleAnnotationSync.AnalyzeAsync(
                            device, deviceBooks, _kindle, token, progress), token),
                        syncToken, isFullSyncTask: true,
                        localizedTitleFactory: () => T("检查 Kindle 书签与批注差异")), allowDuringKindleFullSync: true);
            }
            catch (NotSupportedException)
            {
                annotationSyncSupported = false;
            }
            catch (OperationCanceledException) when (!_lifetimeCancellation.IsCancellationRequested)
            {
                var wasPhase1Minimized = _kindleFullSyncMinimized;
                HideKindleSyncBlockingOverlay();
                if (wasPhase1Minimized) HideBackgroundTaskFlyoutIfAutoOpened();
                SetLocalizedStatusText(DevicePageStatusText, () => T("已取消双向同步检查。"));
                return;
            }
            finally
            {
                _kindleFullSyncTaskId = null;
            }
            HideKindleSyncBlockingOverlay();

            if (!IsCurrentDevice(device)) return;

            var hasAnnotationChanges = annotationPreview?.HasChanges ?? false;
            var unhandledLines = new List<string>();
            var skippedFormats = bookPlan.SkippedLocalBookCount + bookPlan.SkippedDeviceBookCount;
            if (skippedFormats > 0)
                unhandledLines.Add(T("有 {0} 本书的格式暂不支持同步，两端内容保持原样。", skippedFormats));
            if (annotationPreview?.UnsupportedCount is > 0)
                unhandledLines.Add(T("其中 {0} 项暂不处理（位置无法确认、两端时间冲突，或电脑上已清空的笔记），将保持原样。", annotationPreview.UnsupportedCount));
            if (annotationPreview?.SkippedBookCount is > 0)
                unhandledLines.Add(DescribeSkippedKindleAnnotationBooks(annotationPreview.SkippedBookCount, annotationPreview.SkippedBooks));
            if (!bookPlan.HasBookChanges && !hasAnnotationChanges)
            {
                var unsupportedCount = annotationPreview?.UnsupportedCount ?? 0;
                var skippedBookCount = annotationPreview?.SkippedBookCount ?? 0;
                var skippedBooks = annotationPreview?.SkippedBooks;
                string BuildUpToDateMessage()
                {
                    if (skippedFormats > 0 || unsupportedCount > 0 || skippedBookCount > 0)
                    {
                        var lines = new List<string>();
                        if (skippedFormats > 0)
                            lines.Add(T("有 {0} 本书的格式暂不支持同步，两端内容保持原样。", skippedFormats));
                        if (unsupportedCount > 0)
                            lines.Add(T("其中 {0} 项暂不处理（位置无法确认、两端时间冲突，或电脑上已清空的笔记），将保持原样。", unsupportedCount));
                        if (skippedBookCount > 0)
                            lines.Add(DescribeSkippedKindleAnnotationBooks(skippedBookCount, skippedBooks));
                        return T("没有发现可安全同步的差异。") + Environment.NewLine + string.Join(Environment.NewLine, lines);
                    }
                    return annotationSyncSupported
                        ? T("电脑书库与 Kindle 已同步，未发现书籍、书签、划线或批注差异。")
                        : T("书籍已同步，未发现需要传输的差异。（当前 Kindle 未检测到批注数据库，跳过书签与批注同步。）");
                }
                var upToDate = BuildUpToDateMessage();
                SetLocalizedStatusText(DevicePageStatusText,
                    () => BuildUpToDateMessage().ReplaceLineEndings(" · "));
                await ShowMessageAsync(T("Kindle 双向同步"), upToDate);
                return;
            }

            var summaryLines = new List<string>();
            if (bookPlan.BooksToDevice.Count > 0)
            {
                var sample = string.Join("、", bookPlan.BooksToDevice.Take(3).Select(book => $"《{book.Title}》"));
                if (bookPlan.BooksToDevice.Count > 3) sample += T(" 等");
                summaryLines.Add(T("• 书籍（电脑 → Kindle）：{0} 本（{1}）", bookPlan.BooksToDevice.Count, sample));
            }
            if (bookPlan.BooksToComputer.Count > 0)
            {
                var sample = string.Join("、", bookPlan.BooksToComputer.Take(3).Select(book => $"《{book.Title}》"));
                if (bookPlan.BooksToComputer.Count > 3) sample += T(" 等");
                summaryLines.Add(T("• 书籍（Kindle → 电脑）：{0} 本（{1}）", bookPlan.BooksToComputer.Count, sample));
            }
            if (annotationPreview is { HasChanges: true })
            {
                var annToComputer = annotationPreview.Books.Sum(book => book.ChangesToComputer - book.BookmarksToComputer);
                var annToDevice = annotationPreview.Books.Sum(book => book.ChangesToDevice - book.BookmarksToDevice);
                var bmToComputer = annotationPreview.Books.Sum(book => book.BookmarksToComputer);
                var bmToDevice = annotationPreview.Books.Sum(book => book.BookmarksToDevice);
                if (annToComputer > 0 || annToDevice > 0)
                    summaryLines.Add(T("• 划线与批注：导入电脑 {0} 项，写入 Kindle {1} 项", annToComputer, annToDevice));
                if (bmToComputer > 0 || bmToDevice > 0)
                    summaryLines.Add(T("• 书签：导入电脑 {0} 个，写入 Kindle {1} 个", bmToComputer, bmToDevice));
            }
            else if (!annotationSyncSupported)
            {
                summaryLines.Add(T("• 书签、划线与批注：未检测到设备批注数据库，本次仅同步书籍。"));
            }

            summaryLines.AddRange(unhandledLines);
            var confirmed = await ConfirmAsync(
                T("Kindle USB 双向同步"),
                T("检测到以下差异（双向合并，不会自动删除任一端书籍、书签或批注）：")
                + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine, summaryLines)
                + Environment.NewLine + Environment.NewLine
                + T("同步期间请保持 Kindle 解锁，并暂时不要操作设备。"),
                T("开始双向同步"),
                _lifetimeCancellation.Token,
                allowDiagnosticAutoConfirm: false,
                cancelText: T("取消"),
                onViewDetails: () => ShowKindleSyncDiffDetailsOverlay(annotationPreview, bookPlan));
            if (!confirmed || !IsCurrentDevice(device)) return;

            var bookFailures = new List<string>();
            var totalBookSteps = bookPlan.BooksToDevice.Count + bookPlan.BooksToComputer.Count;
            var completedBookSteps = 0;
            var mayHaveAnnotationWork = annotationSyncSupported && (hasAnnotationChanges || totalBookSteps > 0);
            var bookPhaseWeight = mayHaveAnnotationWork ? 85d : 100d;
            ShowKindleSyncBlockingOverlay(
                () => T("正在双向同步 Kindle"),
                () => T("正在准备同步任务…"),
                percent: totalBookSteps > 0 ? 0 : null,
                allowMinimize: true,
                allowCancel: true);

            IProgress<KindleAnnotationSyncProgress> CreateFullSyncAnnotationProgress(double startPercent, double spanPercent)
            {
                long processedBooks = 0;
                long totalBooks = 0;
                return new Progress<KindleAnnotationSyncProgress>(value =>
                {
                    if (value.Stage == KindleAnnotationSyncStage.ProcessingBooks && value.Total > 0)
                    {
                        processedBooks = Math.Min(value.Completed, value.Total);
                        totalBooks = value.Total;
                    }
                    var progressValue = value;
                    Func<string> stageFactory = () =>
                    {
                        var stage = DescribeKindleAnnotationStage(progressValue.Stage);
                        if (!string.IsNullOrWhiteSpace(progressValue.BookTitle))
                            stage += " · 《" + progressValue.BookTitle + "》";
                        if (progressValue.Stage == KindleAnnotationSyncStage.ReadingBook && totalBooks > 0)
                        {
                            var bookIndex = Math.Min(processedBooks + 1, totalBooks);
                            stage += $"（{bookIndex}/{totalBooks}）";
                        }
                        return stage;
                    };
                    double? pct;
                    if (value.Stage == KindleAnnotationSyncStage.ReadingBook && totalBooks > 0)
                    {
                        var bookFraction = Math.Clamp((value.Percentage ?? 0d) / 100d, 0d, 1d);
                        pct = startPercent + spanPercent * Math.Clamp((processedBooks + bookFraction) / totalBooks, 0d, 1d);
                    }
                    else
                    {
                        pct = value.Total <= 0
                            ? startPercent
                            : startPercent + spanPercent * Math.Clamp((double)Math.Min(value.Completed, value.Total) / value.Total, 0, 1);
                    }
                    UpdateKindleSyncBlockingOverlay(stageFactory, pct);
                });
            }

            await TrackDeviceOperationAsync(() => RunKindleFullSyncTrackedTaskAsync(syncToken, async taskToken =>
            {
                // 1. Computer -> Kindle books
                for (var index = 0; index < bookPlan.BooksToDevice.Count; index++)
                {
                    taskToken.ThrowIfCancellationRequested();
                    var book = bookPlan.BooksToDevice[index];
                    var bookTitle = book.Title;
                    var bookIndex = index + 1;
                    var bookCount = bookPlan.BooksToDevice.Count;
                    Func<string> stageFactory = () => T("正在发送书籍到 Kindle：《{0}》（{1}/{2}）…", bookTitle, bookIndex, bookCount);
                    SetLocalizedStatusText(DevicePageStatusText, stageFactory);
                    UpdateKindleSyncBlockingOverlay(stageFactory, totalBookSteps > 0 ? 100d * completedBookSteps / totalBookSteps * (bookPhaseWeight / 100d) : null);
                    PreparedKindleTransfer? prepared = null;
                    using var bookProgress = new CoalescingUiProgress<TransferProgress>(value =>
                    {
                        var fraction = Math.Clamp(value.Percentage, 0d, 100d) / 100d;
                        var overall = totalBookSteps > 0 ? (completedBookSteps + fraction) / totalBookSteps * bookPhaseWeight : 0;
                        UpdateKindleSyncBlockingOverlay(stageFactory, overall);
                    });
                    try
                    {
                        prepared = await PrepareKindleTransferAsync(device, book, progress: null, taskToken);
                        await EnsureCurrentDeviceCancellableAsync(device, taskToken);
                        bookChangesAttempted = true;
                        _deviceBooksDirty = true;
                        await _kindle.SendBookAsync(
                            device,
                            prepared.File,
                            prepared.SourcePath,
                            progress: bookProgress,
                            cancellationToken: taskToken,
                            coverOverridePath: prepared.CoverOverridePath);
                        booksSent++;
                    }
                    catch (OperationCanceledException) when (taskToken.IsCancellationRequested || _lifetimeCancellation.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        bookFailures.Add(T("发送到 Kindle 失败《{0}》：{1}", book.Title, UiText.Localize(exception.Message)));
                    }
                    finally
                    {
                        prepared?.Dispose();
                        completedBookSteps++;
                    }
                }

                // 2. Kindle -> Computer books
                if (bookPlan.BooksToComputer.Count > 0)
                {
                    var tempDirectory = Path.Combine(Path.GetTempPath(), "Libzora", "kindle-full-sync", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tempDirectory);
                    var importPaths = new List<string>();
                    try
                    {
                        for (var index = 0; index < bookPlan.BooksToComputer.Count; index++)
                        {
                            taskToken.ThrowIfCancellationRequested();
                            var kindleBook = bookPlan.BooksToComputer[index];
                            var bookTitle = kindleBook.Title;
                            var bookIndex = index + 1;
                            var bookCount = bookPlan.BooksToComputer.Count;
                            Func<string> stageFactory = () => T("正在从 Kindle 导出书籍：《{0}》（{1}/{2}）…", bookTitle, bookIndex, bookCount);
                            SetLocalizedStatusText(DevicePageStatusText, stageFactory);
                            UpdateKindleSyncBlockingOverlay(stageFactory, totalBookSteps > 0 ? 100d * completedBookSteps / totalBookSteps * (bookPhaseWeight / 100d) : null);
                            var bookDir = Path.Combine(tempDirectory, Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(bookDir);
                            using var bookProgress = new CoalescingUiProgress<TransferProgress>(value =>
                            {
                                var fraction = Math.Clamp(value.Percentage, 0d, 100d) / 100d;
                                var overall = totalBookSteps > 0 ? (completedBookSteps + fraction) / totalBookSteps * bookPhaseWeight : 0;
                                UpdateKindleSyncBlockingOverlay(stageFactory, overall);
                            });
                            try
                            {
                                await EnsureCurrentDeviceCancellableAsync(device, taskToken);
                                var localSource = await _kindle.ExportBookAsync(
                                    device, kindleBook, bookDir, progress: bookProgress, taskToken);
                                var importPath = localSource;
                                if (BookFormatConversionPolicy.Normalize(kindleBook.Format) == "kfx")
                                {
                                    importPath = Path.Combine(bookDir, Path.GetFileNameWithoutExtension(localSource) + ".epub");
                                    await _formatConverter.ConvertAsync(
                                        localSource,
                                        importPath,
                                        progress: null,
                                        taskToken,
                                        new FormatConversionMetadata(kindleBook.Title, kindleBook.Authors));
                                }
                                importPaths.Add(importPath);
                            }
                            catch (OperationCanceledException) when (taskToken.IsCancellationRequested || _lifetimeCancellation.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception exception)
                            {
                                bookFailures.Add(T("从 Kindle 导入失败《{0}》：{1}", kindleBook.Title, UiText.Localize(exception.Message)));
                            }
                            finally
                            {
                                completedBookSteps++;
                            }
                        }

                        if (importPaths.Count > 0)
                        {
                            Func<string> importStageFactory = () => T("正在将导出的书籍导入电脑书库…");
                            SetLocalizedStatusText(DevicePageStatusText, importStageFactory);
                            UpdateKindleSyncBlockingOverlay(importStageFactory, Math.Max(bookPhaseWeight, 82));
                            bookChangesAttempted = true;
                            var importResult = await _library.ImportAsync(importPaths, cancellationToken: taskToken);
                            booksImported = importResult.AddedCount;
                            bookFailures.AddRange(importResult.Items.Where(item => !item.Succeeded).Select(item =>
                                T("从 Kindle 导入失败《{0}》：{1}", Path.GetFileNameWithoutExtension(item.SourcePath), UiText.Localize(item.Message ?? string.Empty))));
                            await ViewModel.RefreshAsync(taskToken);
                            var generated = await AutoGenerateReaderFormatsForImportsAsync(importResult, taskToken);
                            bookFailures.AddRange(generated.Failures);
                        }
                    }
                    finally
                    {
                        try { if (Directory.Exists(tempDirectory)) Directory.Delete(tempDirectory, recursive: true); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }

                // New shared books did not participate in the pre-transfer annotation preview.
                // Re-analyze after successful transfers so one full sync also merges their bookmarks.
                if (annotationSyncSupported && (booksSent > 0 || booksImported > 0))
                {
                    taskToken.ThrowIfCancellationRequested();
                    if (booksSent > 0)
                    {
                        await RefreshDeviceBooksAfterTransferAsync(device, taskToken);
                        if (_deviceBookScanFailed || _deviceBooksShowingCache || !_deviceBooksLoaded)
                            throw new IOException(UiText.Localize(DevicePageStatusText.Text ?? string.Empty));
                        deviceBooks = DeviceBooks.Select(card => card.Book).ToArray();
                    }
                    await EnsureCurrentDeviceCancellableAsync(device, taskToken);
                    var analyzeProgress = CreateFullSyncAnnotationProgress(bookPhaseWeight, 7);
                    annotationPreview = await Task.Run(() => _kindleAnnotationSync.AnalyzeAsync(
                        device, deviceBooks, _kindle, taskToken, analyzeProgress), taskToken);
                    hasAnnotationChanges = annotationPreview.HasChanges;
                }

                // 3. Highlights, Notes, and Bookmarks bidirectional sync
                if (annotationSyncSupported && hasAnnotationChanges)
                {
                    taskToken.ThrowIfCancellationRequested();
                    SetKindleSyncCancelEnabled(false);
                    var writeStart = totalBookSteps > 0 ? 92d : 0d;
                    UpdateKindleSyncBlockingOverlay(() => T("正在自动备份并同步书签、划线与批注…"), writeStart);
                    var syncProgress = CreateFullSyncAnnotationProgress(writeStart, 100d - writeStart);
                    annotationChangesAttempted = true;
                    annotationResult = await Task.Run(() => _kindleAnnotationSync.SynchronizeAsync(
                        device, deviceBooks, _kindle, _lifetimeCancellation.Token, syncProgress),
                        _lifetimeCancellation.Token);
                }
                if (bookFailures.Count > 0)
                    throw new IOException(T("部分书籍失败（{0} 本）：{1}", bookFailures.Count, string.Join("；", bookFailures.Take(3))));
            }), allowDuringKindleFullSync: true);
            var wasMinimized = _kindleFullSyncMinimized;
            HideKindleSyncBlockingOverlay();
            if (wasMinimized) HideBackgroundTaskFlyoutIfAutoOpened();

            if (_lifetimeCancellation.IsCancellationRequested) return;

            await RefreshKindleFullSyncChangesAsync(device, bookChangesAttempted, annotationChangesAttempted);

            string BuildCompletionMessage()
            {
                var doneLines = new List<string>();
                if (booksSent > 0 || booksImported > 0)
                    doneLines.Add(T("书籍：发送到 Kindle {0} 本，导入电脑 {1} 本。", booksSent, booksImported));
                if (annotationResult is not null)
                {
                    var annIn = annotationResult.ChangesToComputer - annotationResult.BookmarksToComputer;
                    var annOut = annotationResult.ChangesToDevice - annotationResult.BookmarksToDevice;
                    if (annIn > 0 || annOut > 0)
                        doneLines.Add(T("划线与批注：导入电脑 {0} 项，写入 Kindle {1} 项。", annIn, annOut));
                    if (annotationResult.BookmarksToComputer > 0 || annotationResult.BookmarksToDevice > 0)
                        doneLines.Add(T("书签：导入电脑 {0} 个，写入 Kindle {1} 个。", annotationResult.BookmarksToComputer, annotationResult.BookmarksToDevice));
                    if (!string.IsNullOrWhiteSpace(annotationResult.LocalBackupPath))
                        doneLines.Add(T("本机备份：{0}", annotationResult.LocalBackupPath));
                    if (annotationResult.ChangesToDevice > 0 && device.Transport != KindleTransport.MassStorage)
                        doneLines.Add(T("如果 Kindle 上暂未显示新书签或批注，请断开连接后重启 Kindle 再查看。"));
                }
                if (skippedFormats > 0)
                    doneLines.Add(T("有 {0} 本书的格式暂不支持同步，两端内容保持原样。", skippedFormats));
                var unsupportedAnnotations = annotationResult?.UnsupportedCount ?? annotationPreview?.UnsupportedCount ?? 0;
                var skippedAnnotationBooks = annotationResult?.SkippedBookCount ?? annotationPreview?.SkippedBookCount ?? 0;
                if (unsupportedAnnotations > 0)
                    doneLines.Add(T("{0} 项未同步（位置无法确认、两端时间冲突，或电脑上已清空的笔记）。", unsupportedAnnotations));
                if (skippedAnnotationBooks > 0)
                    doneLines.Add(DescribeSkippedKindleAnnotationBooks(skippedAnnotationBooks,
                        annotationResult?.SkippedBooks ?? annotationPreview?.SkippedBooks));
                if (doneLines.Count == 0)
                    doneLines.Add(T("双向同步已完成。"));
                return string.Join(Environment.NewLine, doneLines);
            }

            var completion = BuildCompletionMessage();
            SetLocalizedStatusText(DevicePageStatusText,
                () => BuildCompletionMessage().ReplaceLineEndings(" · "));
            await ShowMessageAsync(T("Kindle 双向同步完成"), completion);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            HideKindleSyncBlockingOverlay();
            HideBackgroundTaskFlyoutIfAutoOpened();
            await RefreshKindleFullSyncChangesAsync(device, bookChangesAttempted, annotationChangesAttempted);
            SetLocalizedStatusText(DevicePageStatusText, () => T("已取消双向同步。"));
        }
        catch (Exception exception)
        {
            HideKindleSyncBlockingOverlay();
            HideBackgroundTaskFlyoutIfAutoOpened();
            await RefreshKindleFullSyncChangesAsync(device, bookChangesAttempted, annotationChangesAttempted);
            var errorMessage = exception.Message;
            Func<string> messageFactory = () => T("Kindle 双向同步失败：{0}", UiText.Localize(errorMessage));
            var message = messageFactory();
            SetLocalizedStatusText(DevicePageStatusText, messageFactory);
            await ShowMessageAsync(T("Kindle 双向同步失败"), message);
        }
        finally
        {
            HideKindleSyncBlockingOverlay();
            _kindleFullSyncTaskId = null;
            _kindleFullSyncTaskContext = null;
            if (ReferenceEquals(_kindleFullSyncCancellation, syncCancellation))
                _kindleFullSyncCancellation = null;
            _kindleFullSyncBusy = false;
            UpdateKindleFullSyncButtonState();
            UpdateKindleAnnotationSyncButtonVisibility();
        }
    }

    private async Task RefreshKindleFullSyncChangesAsync(KindleDevice device, bool booksAttempted, bool annotationsAttempted)
    {
        try
        {
            if (booksAttempted)
            {
                await ViewModel.RefreshAsync(_lifetimeCancellation.Token);
                await RefreshCollectionsAsync();
                await RefreshDeviceBooksAsync(_lifetimeCancellation.Token);
                await RefreshBookSyncStatusesAsync(_lifetimeCancellation.Token);
                UpdateLibraryUi();
            }
            if (annotationsAttempted) await RefreshAfterKindleAnnotationSyncAsync(device);
        }
        catch (Exception exception)
        {
            // Refresh failures must not hide the original partial sync outcome.
            MarkReadingMaterialsDirty();
            LogSendDiagnostic(nameof(RefreshKindleFullSyncChangesAsync), exception);
        }
    }

    private async Task RunKindleFullSyncTrackedTaskAsync(
        CancellationToken syncToken,
        Func<CancellationToken, Task> operation)
    {
        ExceptionDispatchInfo? failure = null;
        var handle = BackgroundTasks.Start(T("双向同步 Kindle"), BackgroundTaskKind.Other, async (context, taskToken) =>
        {
            _kindleFullSyncTaskContext = context;
            if (_kindleSyncOverlayStageFactory is { } stageFactory)
            {
                var current = _kindleSyncOverlayPercent is { } v ? (int?)Math.Clamp((int)Math.Round(v), 0, 100) : null;
                context.ReportLocalizedProgress(stageFactory, current, current.HasValue ? 100 : null);
            }
            using var combined = CancellationTokenSource.CreateLinkedTokenSource(syncToken, taskToken);
            try { await operation(combined.Token); }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
                throw;
            }
            finally
            {
                _kindleFullSyncTaskContext = null;
            }
        }, syncToken, allowRetry: false,
            localizedTitleFactory: () => T("双向同步 Kindle"));
        _kindleFullSyncTaskId = handle.Id;
        await handle.Completion;
        failure?.Throw();
    }
}
