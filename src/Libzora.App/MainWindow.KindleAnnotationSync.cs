using System.Runtime.ExceptionServices;
using Avalonia.Interactivity;
using Libzora.Core;

namespace Libzora;

public partial class MainWindow
{
    private string? _lastKindleAnnotationSyncPromptSignature;
    private string? _kindleAnnotationAutoCheckedIdentity;
    private CancellationTokenSource? _kindleAnnotationAnalysisCancellation;
    private bool _kindleAnnotationSyncPromptBusy;

    /// <summary>
    /// Kindle annotation work is reported in the task record instead of an
    /// inline panel. Writes are display-only so they cannot be cancelled
    /// between backing up and replacing the device database.
    /// </summary>
    private async Task<T> RunKindleAnnotationTaskAsync<T>(
        string title,
        bool cancellable,
        Func<IProgress<KindleAnnotationSyncProgress>, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken,
        bool isFullSyncTask = false,
        Func<string>? localizedTitleFactory = null)
    {
        T result = default!;
        var ownsOverlay = isFullSyncTask || !_kindleFullSyncBusy;
        var acceptProgress = true;
        ExceptionDispatchInfo? failure = null;
        var handle = BackgroundTasks.Start(title, BackgroundTaskKind.Other, async (context, token) =>
        {
            context.ReportLocalizedProgress(() => DescribeKindleAnnotationStage(KindleAnnotationSyncStage.ReadingDevice));
            long processedBooks = 0;
            long totalBooks = 0;
            var progress = new Progress<KindleAnnotationSyncProgress>(value =>
            {
                if (!acceptProgress) return;
                if (value.Stage == KindleAnnotationSyncStage.ProcessingBooks && value.Total > 0)
                {
                    processedBooks = Math.Min(value.Completed, value.Total);
                    totalBooks = value.Total;
                }
                var stageProcessedBooks = processedBooks;
                var stageTotalBooks = totalBooks;
                string BuildStage()
                {
                    var localized = DescribeKindleAnnotationStage(value.Stage);
                    if (!string.IsNullOrWhiteSpace(value.BookTitle)) localized += " · 《" + value.BookTitle + "》";
                    if (value.Stage == KindleAnnotationSyncStage.ReadingBook && stageTotalBooks > 0)
                    {
                        var bookIndex = Math.Min(stageProcessedBooks + 1, stageTotalBooks);
                        localized += $"（{bookIndex}/{stageTotalBooks}）";
                    }
                    return localized;
                }
                if (value.Stage == KindleAnnotationSyncStage.ReadingBook && totalBooks > 0)
                {
                    var bookFraction = Math.Clamp((value.Percentage ?? 0d) / 100d, 0d, 1d);
                    var overallPct = Math.Clamp(100d * (processedBooks + bookFraction) / totalBooks, 0d, 100d);
                    context.ReportLocalizedProgress(BuildStage, (int)Math.Round(overallPct), 100);
                    if (ownsOverlay) UpdateKindleSyncBlockingOverlay(BuildStage, overallPct);
                }
                else if (value.Total <= 0)
                {
                    context.ReportLocalizedProgress(BuildStage);
                    if (ownsOverlay) UpdateKindleSyncBlockingOverlay(BuildStage);
                }
                else if (value.Stage is KindleAnnotationSyncStage.ProcessingBooks
                         or KindleAnnotationSyncStage.ImportingToComputer
                         && value.Total <= int.MaxValue)
                {
                    context.ReportLocalizedProgress(BuildStage, (int)Math.Min(value.Completed, value.Total), (int)value.Total);
                    if (ownsOverlay) UpdateKindleSyncBlockingOverlay(BuildStage, 100d * Math.Min(value.Completed, value.Total) / value.Total);
                }
                else
                {
                    var pct = Math.Round(value.Percentage ?? 0);
                    context.ReportLocalizedProgress(BuildStage, (int)pct, 100);
                    if (ownsOverlay) UpdateKindleSyncBlockingOverlay(BuildStage, pct);
                }
            });
            try { result = await operation(progress, token); }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
                throw;
            }
            finally { acceptProgress = false; }
        }, cancellationToken, allowRetry: false, localizedTitleFactory: localizedTitleFactory);
        if (isFullSyncTask) _kindleFullSyncTaskId = handle.Id;
        if (!cancellable) _displayOnlyTaskIds.Add(handle.Id);
        await handle.Completion;
        failure?.Throw();
        return result;
    }

    private static string DescribeKindleAnnotationStage(KindleAnnotationSyncStage stage) => stage switch
    {
        KindleAnnotationSyncStage.ReadingDevice => T("正在读取 Kindle 批注"),
        KindleAnnotationSyncStage.MatchingBooks => T("正在匹配共同书籍"),
        KindleAnnotationSyncStage.ProcessingBooks => T("正在检查书籍批注"),
        KindleAnnotationSyncStage.ReadingBook => T("正在读取划线原文"),
        KindleAnnotationSyncStage.ImportingToComputer => T("正在更新电脑批注"),
        KindleAnnotationSyncStage.PreparingWrite => T("正在准备同步内容"),
        KindleAnnotationSyncStage.BackingUp => T("正在备份批注"),
        KindleAnnotationSyncStage.WritingToDevice => T("正在写入 Kindle 批注"),
        KindleAnnotationSyncStage.Verifying => T("正在读回校验"),
        KindleAnnotationSyncStage.Ready => T("批注检查完成"),
        _ => T("批注同步完成")
    };

    private void ResetKindleAnnotationSyncPrompt()
    {
        _lastKindleAnnotationSyncPromptSignature = null;
        _kindleAnnotationAutoCheckedIdentity = null;
    }

    /// <summary>
    /// Analysis only reads the device, so disconnecting or ejecting cancels it
    /// instead of waiting for every shared book to be copied.
    /// </summary>
    private void CancelKindleAnnotationAnalysis()
    {
        try { _kindleAnnotationAnalysisCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        try { _kindleClippingReadCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void UpdateKindleAnnotationSyncButtonVisibility()
    {
        SyncKindleAnnotationsButton.IsVisible = ReadingMaterialsPage.IsVisible
            && !_readingMaterialsExportMode
            && CurrentDevice is { CanReadNotes: true } device
            && device.Profile.Family == ReaderDeviceFamily.Kindle
            && _kindle is not null;
        SyncKindleAnnotationsButton.IsEnabled = !_kindleAnnotationSyncPromptBusy
            && !_kindleFullSyncBusy
            && _deviceBooksLoaded && !_deviceBooksShowingCache && !_deviceBookScanFailed
            && DeviceBooks.Count > 0 && !HasActiveDeviceOperations;
        UpdateKindleFullSyncButtonState();
    }

    private async void SyncKindleAnnotationsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (CurrentDevice is not { CanReadNotes: true } device || _kindle is null) return;
        ResetKindleAnnotationSyncPrompt();
        await PromptKindleAnnotationSyncIfNeededAsync(device, manual: true);
    }

    private async Task PromptKindleAnnotationSyncIfNeededAsync(
        KindleDevice device,
        bool manual = false)
    {
        if (_kindle is null
            || _kindleAnnotationSyncPromptBusy
            || _kindleFullSyncBusy
            || _readingMaterialsExportMode
            || !ReadingMaterialsPage.IsVisible
            || device.Profile.Family != ReaderDeviceFamily.Kindle
            || !IsCurrentDevice(device)
            || _confirmationCompletion is not null
            || _bookRemovalCompletion is not null
            || _deviceDuplicateCompletion is not null
            || _messageCompletion is not null)
            return;
        if (!_deviceBooksLoaded
            || _deviceBooksShowingCache
            || _deviceBookScanFailed
            || DeviceBooks.Count == 0
            || HasActiveDeviceOperations)
        {
            if (manual)
                SetReadingMaterialsStatus(() => T("请先完成 Kindle 书籍扫描，并等待其他设备任务结束后再同步批注。"));
            return;
        }
        // Automatic checks run once per connection; the toolbar button can
        // always re-check the database, reusing unchanged book text.
        if (!manual && string.Equals(
                _kindleAnnotationAutoCheckedIdentity, device.Identity, StringComparison.Ordinal))
            return;
        _kindleAnnotationAutoCheckedIdentity = device.Identity;

        _kindleAnnotationSyncPromptBusy = true;
        UpdateKindleAnnotationSyncButtonVisibility();
        var analysisCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
        _kindleAnnotationAnalysisCancellation = analysisCancellation;
        try
        {
            var booksToCheck = DeviceBooks.Select(card => card.Book).ToArray();
            KindleAnnotationSyncPreview? preview = null;
            // Analysis copies books from the device, so it must be visible to
            // eject and other device work like any other transfer. It only
            // reads, so it can be cancelled from the task record.
            await TrackDeviceOperationAsync(async () =>
                preview = await RunKindleAnnotationTaskAsync(
                    T("检查 Kindle 批注差异"),
                    cancellable: true,
                    (progress, token) => Task.Run(() => _kindleAnnotationSync.AnalyzeAsync(
                        device, booksToCheck, _kindle, token, progress), token),
                    analysisCancellation.Token,
                    localizedTitleFactory: () => T("检查 Kindle 批注差异")));
            if (preview is null || !IsCurrentDevice(device)
                || !ReadingMaterialsPage.IsVisible || _readingMaterialsExportMode) return;
            if (!preview.HasChanges)
            {
                _lastKindleAnnotationSyncPromptSignature = null;
                if (manual)
                {
                    var unsupportedCount = preview.UnsupportedCount;
                    var skippedBookCount = preview.SkippedBookCount;
                    var skippedBooks = preview.SkippedBooks?.ToArray();
                    var comparedBookCount = preview.ComparedBookCount;
                    string BuildNoChangesMessage()
                    {
                        var text = unsupportedCount > 0
                            ? T("没有发现可安全同步的差异；{0} 项未处理（位置无法确认、两端时间冲突，或电脑上已清空的笔记不会删除 Kindle 上的内容）。", unsupportedCount)
                            : skippedBookCount > 0
                                ? T("没有发现可安全同步的差异。")
                                : comparedBookCount == 0
                                    ? T("未找到可确认身份的共同书籍。请先在电脑书库和 Kindle 上保存同一版本的书籍。")
                                    : T("已检查 {0} 本共同书籍，未发现批注差异。", comparedBookCount);
                        if (skippedBookCount > 0)
                            text += Environment.NewLine + DescribeSkippedKindleAnnotationBooks(skippedBookCount, skippedBooks);
                        return text;
                    }
                    var message = BuildNoChangesMessage();
                    SetReadingMaterialsStatus(BuildNoChangesMessage);
                    await ShowMessageAsync(T("Kindle 批注"), message);
                }
                return;
            }
            if (!manual && string.Equals(
                    preview.Signature,
                    _lastKindleAnnotationSyncPromptSignature,
                    StringComparison.Ordinal))
                return;

            _lastKindleAnnotationSyncPromptSignature = preview.Signature;
            var details = string.Join(
                Environment.NewLine,
                preview.Books
                    .Where(book => book.ChangesToComputer + book.ChangesToDevice > 0)
                    .Take(6)
                    .Select(book => $"《{book.LocalTitle}》 · {DescribeKindleSyncBookCounts(book)}"));
            var more = preview.BookCount > 6
                ? Environment.NewLine + T("另有 {0} 本书存在差异。", preview.BookCount - 6)
                : string.Empty;
            var unsupported = preview.UnsupportedCount > 0
                ? Environment.NewLine + Environment.NewLine
                    + T("其中 {0} 项暂不处理（位置无法确认、两端时间冲突，或电脑上已清空的笔记），将保持原样。", preview.UnsupportedCount)
                : string.Empty;
            if (preview.SkippedBookCount > 0)
                unsupported += Environment.NewLine + Environment.NewLine
                    + DescribeSkippedKindleAnnotationBooks(preview.SkippedBookCount, preview.SkippedBooks);
            var confirmed = await ConfirmAsync(
                T("发现 Kindle 批注差异"),
                T(
                    "检测到 {0} 本共同书籍的批注不一致。同步会合并两端记录；同一条划线存在不同笔记时，以更新时间较新的内容为准，不会自动删除任一端独有记录。",
                    preview.BookCount)
                + Environment.NewLine + Environment.NewLine
                + details
                + more
                + unsupported
                + Environment.NewLine + Environment.NewLine
                + T("同步期间请保持 Kindle 解锁，并暂时不要操作设备。"),
                T("立即同步"),
                _lifetimeCancellation.Token,
                allowDiagnosticAutoConfirm: false,
                cancelText: T("稍后"),
                onViewDetails: () => ShowKindleSyncDiffDetailsOverlay(preview));
            if (!confirmed || !IsCurrentDevice(device)
                || !ReadingMaterialsPage.IsVisible || _readingMaterialsExportMode) return;

            var booksToSync = DeviceBooks.Select(card => card.Book).ToArray();

            KindleAnnotationSyncResult? result = null;
            Exception? failure = null;
            ShowKindleSyncBlockingOverlay(
                () => T("正在同步 Kindle 书签与批注"),
                () => T("正在自动备份并准备写入…"));
            try
            {
                await TrackDeviceOperationAsync(async () =>
                {
                    try
                    {
                        result = await RunKindleAnnotationTaskAsync(
                            T("同步 Kindle 批注"),
                            cancellable: false,
                            (progress, _) => Task.Run(() => _kindleAnnotationSync.SynchronizeAsync(
                                device, booksToSync, _kindle, _lifetimeCancellation.Token, progress),
                                _lifetimeCancellation.Token),
                            _lifetimeCancellation.Token,
                            localizedTitleFactory: () => T("同步 Kindle 批注"));
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                    }
                });
            }
            finally
            {
                HideKindleSyncBlockingOverlay();
            }
            if (_lifetimeCancellation.IsCancellationRequested) return;
            if (failure is not null)
            {
                // Local imports precede device writes. Even a failed write
                // must invalidate both lists and show any committed imports.
                await RefreshAfterKindleAnnotationSyncAsync(device);
                var failureMessage = failure.Message;
                int? importedChanges = failure is KindleAnnotationSyncException partial
                    ? partial.ChangesToComputer
                    : null;
                string BuildFailureMessage() => importedChanges is { } changes
                    ? T("批注同步未完成，电脑端已更新 {0} 项。请重新检查差异后重试。", changes)
                        + Environment.NewLine + UiText.Localize(failureMessage)
                    : T("Kindle 批注同步失败：{0}", UiText.Localize(failureMessage));
                var message = BuildFailureMessage();
                SetReadingMaterialsStatus(() => BuildFailureMessage().ReplaceLineEndings(" · "));
                await ShowMessageAsync(
                    T("批注同步失败"),
                    message);
                _lastKindleAnnotationSyncPromptSignature = null;
                return;
            }
            if (result is null) return;

            _lastKindleAnnotationSyncPromptSignature = null;
            await RefreshAfterKindleAnnotationSyncAsync(device);
            var completion = T(
                "批注与书签同步完成：导入电脑 {0} 项（含书签 {1} 个），写入 Kindle {2} 项（含书签 {3} 个）。",
                result.ChangesToComputer,
                result.BookmarksToComputer,
                result.ChangesToDevice,
                result.BookmarksToDevice);
            if (result.UnsupportedCount > 0)
                completion += Environment.NewLine
                    + T("{0} 项未同步（位置无法确认、两端时间冲突，或电脑上已清空的笔记）。", result.UnsupportedCount);
            if (result.SkippedBookCount > 0)
                completion += Environment.NewLine + DescribeSkippedKindleAnnotationBooks(result.SkippedBookCount, result.SkippedBooks);
            if (!string.IsNullOrWhiteSpace(result.LocalBackupPath))
                completion += Environment.NewLine
                    + T("本机备份：{0}", result.LocalBackupPath);
            // In MTP mode the Kindle keeps running and may hold the database
            // in memory; a restart makes it reload the replaced file.
            if (result.ChangesToDevice > 0 && device.Transport != KindleTransport.MassStorage)
                completion += Environment.NewLine
                    + T("如果 Kindle 上暂未显示新批注，请断开连接后重启 Kindle 再查看。");
            SetReadingMaterialsStatus(() => string.Empty, visible: false);
            await ShowMessageAsync(T("批注同步完成"), completion);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            // The read-only check was cancelled from the task record, or by a
            // disconnect or eject; the record already shows it as cancelled.
        }
        catch (Exception exception)
        {
            var errorMessage = exception.Message;
            string BuildFailureMessage() => T(
                "检查 Kindle 批注差异失败：{0}",
                UiText.Localize(errorMessage));
            var message = BuildFailureMessage();
            SetReadingMaterialsStatus(BuildFailureMessage);
            if (manual && ReadingMaterialsPage.IsVisible && IsCurrentDevice(device))
                await ShowMessageAsync(T("Kindle 批注"), message);
        }
        finally
        {
            if (ReferenceEquals(_kindleAnnotationAnalysisCancellation, analysisCancellation))
                _kindleAnnotationAnalysisCancellation = null;
            analysisCancellation.Dispose();
            _kindleAnnotationSyncPromptBusy = false;
            UpdateKindleAnnotationSyncButtonVisibility();
        }
    }

    private async Task RefreshAfterKindleAnnotationSyncAsync(KindleDevice device)
    {
        RequestKindleClippingReload(device);
        MarkReadingMaterialsDirty();
        if (ReadingMaterialsPage.IsVisible)
            await RefreshReadingMaterialsAsync();
    }

    private static string DescribeSkippedKindleAnnotationBooks(int count, IReadOnlyList<KindleAnnotationSkippedBook>? books)
    {
        var pdfTitles = books?.Where(book => book.IsPdf).Select(book => book.Title).ToArray() ?? [];
        var otherTitles = books?.Where(book => !book.IsPdf).Select(book => book.Title).ToArray() ?? [];
        var messages = new List<string>();
        if (pdfTitles.Length > 0)
        {
            messages.Add(T("PDF 批注和书签暂不支持同步，PDF 文件仍可双向传输。"));
            messages.Add(DescribeSkippedKindleBookTitles(pdfTitles));
        }
        if (count > pdfTitles.Length)
        {
            messages.Add(T("{0} 本书未处理（格式或书籍身份无法确认），两端内容保持原样。", count - pdfTitles.Length));
            if (otherTitles.Length > 0) messages.Add(DescribeSkippedKindleBookTitles(otherTitles));
        }
        return string.Join(Environment.NewLine, messages);
    }

    private static string DescribeSkippedKindleBookTitles(IReadOnlyList<string> titles) =>
        T("未处理的书籍：{0}", string.Join(Environment.NewLine, titles.Select(title =>
            "《" + (string.IsNullOrWhiteSpace(title) ? T("未命名书籍") : title.Trim()) + "》")));
}
