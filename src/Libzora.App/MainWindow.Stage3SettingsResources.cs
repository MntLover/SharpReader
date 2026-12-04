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
/// Local font and dictionary management in settings.
/// </summary>
public partial class MainWindow
{

    private async void RefreshLocalResourcesButton_Click(object? sender, RoutedEventArgs e)
    {
        await RefreshManagedResourcesAsync(_lifetimeCancellation.Token);
        SettingsStatusText.Text = T("本地字体与字典列表已刷新。");
    }

    private async void ImportFontButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return;
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("导入本地字体"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(T("字体")) { Patterns = ["*.ttf", "*.otf", "*.woff", "*.woff2"] }]
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            await RecordResourceActionAsync(T("导入本地字体"), Path.GetFileNameWithoutExtension(path), token => _fontLibrary.ImportAsync(path, token), _lifetimeCancellation.Token,
                localizedTitleFactory: () => T("导入本地字体"));
            await RefreshManagedResourcesAsync(_lifetimeCancellation.Token);
            FontManagementStatusText.Text = T("字体已导入。");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            FontManagementStatusText.Text = T("字体导入失败：{0}", UiText.Localize(exception.Message));
        }
    }

    private async void RemoveFontButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ManagedFontList.SelectedItem is not ManagedFont font) return;
        try
        {
            await RecordResourceActionAsync(T("删除本地字体"), font.DisplayName, token => _fontLibrary.RemoveAsync(font.Id, token), _lifetimeCancellation.Token,
                localizedTitleFactory: () => T("删除本地字体"));
            await RefreshManagedResourcesAsync(_lifetimeCancellation.Token);
            FontManagementStatusText.Text = T("字体已移除。");
        }
        catch (Exception exception)
        {
            FontManagementStatusText.Text = T("字体移除失败：{0}", UiText.Localize(exception.Message));
        }
    }

    private void ImportDictionaryButton_Click(object? sender, RoutedEventArgs e) =>
        OpenImportSourceMenu(ImportDictionaryButton, ImportDictionaryFiles_Click, ImportDictionaryFolder_Click);

    private async void ImportDictionaryFiles_Click(object? sender, RoutedEventArgs e) =>
        await PickAndImportLocalDictionariesAsync(async topLevel =>
            await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("导入词典文件"),
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType(T("支持的词典"))
                    {
                        Patterns = ["*.mdx", "*.azw", "*.mobi", "*.prc", "*.txt", "*.tsv", "*.csv"]
                    }
                ]
            }));

    private async void ImportDictionaryFolder_Click(object? sender, RoutedEventArgs e) =>
        await PickAndImportLocalDictionariesAsync(async topLevel =>
            await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = T("选择词典文件夹"),
                AllowMultiple = true
            }));

    private async Task PickAndImportLocalDictionariesAsync(
        Func<TopLevel, Task<IEnumerable<IStorageItem>>> pickItemsAsync)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return;
            var items = await pickItemsAsync(topLevel);
            var paths = items
                .Select(item => item.TryGetLocalPath())
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Cast<string>()
                .ToArray();
            if (paths.Length == 0) return;
            await ConfirmAndImportLocalDictionariesAsync(paths);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DictionaryResultText.Text = T("字典导入失败：{0}", UiText.Localize(exception.Message));
            await ShowMessageAsync(T("词典导入失败"), UiText.Localize(exception.Message));
        }
    }

    private bool _dictionaryImportBusy;

    private void DictionaryManagementSection_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = LibraryDropImportPolicy.CanAccept(e.DataTransfer)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DictionaryManagementSection_Drop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            var draggedPaths = LibraryDropImportPolicy.GetLocalPaths(e.DataTransfer);
            if (draggedPaths.Length > 0)
            {
                // The source application may still hold a handle during the
                // Drop event; let it finish before parsing the dictionary.
                await Dispatcher.UIThread.InvokeAsync(() => { });
                await ConfirmAndImportLocalDictionariesAsync(draggedPaths);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DictionaryResultText.Text = T("字典导入失败：{0}", UiText.Localize(exception.Message));
            await ShowMessageAsync(T("词典导入失败"), UiText.Localize(exception.Message));
        }
    }

    private async Task ConfirmAndImportLocalDictionariesAsync(IEnumerable<string> selectedPaths)
    {
        if (_dictionaryImportBusy) return;
        var discovery = await Task.Run(
            () => DictionaryImportDiscovery.Inspect(selectedPaths, LocalDictionaryExtensions),
            _lifetimeCancellation.Token);
        if (discovery.DictionaryFiles.Count == 0)
        {
            var message = discovery.StylesheetFiles.Count > 0 || discovery.CompanionFiles.Count > 0
                ? T("所选位置仅发现样式表或伴随文件，未找到可导入的词典文件。支持 MDX、AZW、MOBI、PRC、TXT、TSV 和 CSV。")
                : T("所选位置没有找到可导入的词典文件。支持 MDX、AZW、MOBI、PRC、TXT、TSV 和 CSV。");
            DictionaryResultText.Text = message;
            await ShowMessageAsync(T("无法导入词典"), message);
            return;
        }

        var summary = discovery.BuildConfirmationMessage(T);
        var confirmed = await ConfirmAsync(
            T("确认导入词典"),
            summary,
            primaryText: T("确认导入"),
            cancelText: T("取消"),
            cancellationToken: _lifetimeCancellation.Token);
        if (!confirmed)
        {
            DictionaryResultText.Text = T("已取消词典导入。");
            return;
        }

        await ImportLocalDictionaryPathsAsync(discovery.DictionaryFiles);
    }

    private static bool IsSupportedLocalDictionaryPath(string path) =>
        LocalDictionaryExtensions.Contains(Path.GetExtension(path));

    private async Task ImportLocalDictionaryPathsAsync(IEnumerable<string> sourcePaths)
    {
        var paths = sourcePaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Where(IsSupportedLocalDictionaryPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0)
        {
            var message = T("没有找到可导入的词典文件。");
            DictionaryResultText.Text = message;
            await ShowMessageAsync(T("词典导入失败"), message);
            return;
        }

        if (_dictionaryImportBusy) return;
        _dictionaryImportBusy = true;
        ImportDictionaryButton.IsEnabled = false;
        DictionaryImportProgressPanel.IsVisible = true;
        DictionaryImportProgressBar.IsIndeterminate = true;
        DictionaryImportStatusText.Text = T("读取词典");
        var importClock = System.Diagnostics.Stopwatch.StartNew();
        var status = T("读取词典");
        var statusTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        statusTimer.Tick += (_, _) => DictionaryImportStatusText.Text = status + "\n" + T("已用时间：{0}", importClock.Elapsed.ToString(@"hh\:mm\:ss"));
        statusTimer.Start();
        try
        {
            var knownIds = (await _dictionaryService.ListAsync(_lifetimeCancellation.Token))
                .Select(dictionary => dictionary.Id)
                .ToHashSet(StringComparer.Ordinal);
            var importedCount = 0;
            var skippedDuplicateCount = 0;
            var failures = new List<string>();
            foreach (var path in paths)
            {
                try
                {
                    var fileIndex = Array.IndexOf(paths, path) + 1;
                    var progress = new Progress<DictionaryImportProgress>(update =>
                    {
                        status = $"{fileIndex}/{paths.Length} · {Path.GetFileName(path)}\n{T(update.Stage)} · {update.EntryCount:N0} " + T("词条")
                            + (update.Percent is { } percent ? $" · {percent:F0}%" : "")
                            + (string.IsNullOrWhiteSpace(update.Detail) ? "" : "\n" + UiText.Localize(update.Detail));
                        DictionaryImportStatusText.Text = status + "\n" + T("已用时间：{0}", importClock.Elapsed.ToString(@"hh\:mm\:ss"));
                        DictionaryImportProgressBar.IsIndeterminate = update.Percent is null;
                        DictionaryImportProgressBar.Value = update.Percent ?? 0;
                    });
                    var imported = await RecordResourceOperationAsync(T("导入本地词典"), Path.GetFileNameWithoutExtension(path), token => Task.Run(() => _dictionaryService.ImportAsync(path,
                        cancellationToken: token, progress: progress), token), _lifetimeCancellation.Token,
                        localizedTitleFactory: () => T("导入本地词典"));
                    if (knownIds.Add(imported.Id)) importedCount++;
                    else skippedDuplicateCount++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failures.Add(T("{0}：{1}", Path.GetFileName(path), UiText.Localize(exception.Message)));
                }
            }

            await RefreshManagedResourcesAsync(_lifetimeCancellation.Token);
            var resultLines = new List<string>();
            if (importedCount > 0)
                resultLines.Add(T("成功导入 {0} 个词典。", importedCount));
            if (skippedDuplicateCount > 0)
                resultLines.Add(T("跳过 {0} 个重复词典。", skippedDuplicateCount));
            if (failures.Count > 0)
            {
                resultLines.Add(T("有 {0} 个词典导入失败：", failures.Count));
                resultLines.AddRange(failures);
            }

            var resultMessage = string.Join(Environment.NewLine, resultLines);
            var resultTitle = T("词典导入完成");
            if (failures.Count > 0)
            {
                if (importedCount + skippedDuplicateCount == 0)
                    resultTitle = T("词典导入失败");
            }
            else if (skippedDuplicateCount > 0 && importedCount == 0)
            {
                resultTitle = T("已跳过重复词典");
            }
            else if (importedCount > 0 && skippedDuplicateCount == 0)
            {
                resultTitle = T("词典导入成功");
            }
            DictionaryResultText.Text = resultMessage;
            await ShowMessageAsync(resultTitle, resultMessage);
        }
        finally
        {
            statusTimer.Stop();
            _dictionaryImportBusy = false;
            ImportDictionaryButton.IsEnabled = true;
            DictionaryImportProgressPanel.IsVisible = false;
        }
    }

    private async void RemoveDictionaryButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: DictionaryDefinition dictionary }) return;
        try
        {
            await RecordResourceActionAsync(T("删除本地词典"), dictionary.Name, token => _dictionaryService.RemoveAsync(dictionary.Id, token), _lifetimeCancellation.Token,
                localizedTitleFactory: () => T("删除本地词典"));
            await RefreshManagedResourcesAsync(_lifetimeCancellation.Token);
            DictionaryResultText.Text = T("词典已移除。");
        }
        catch (Exception exception)
        {
            DictionaryResultText.Text = T("词典移除失败：{0}", UiText.Localize(exception.Message));
        }
    }

    private async void DictionaryEnabled_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: DictionaryDefinition dictionary } check) return;
        check.IsEnabled = false;
        try
        {
            await _dictionaryService.SetEnabledAsync(dictionary.Id, check.IsChecked == true, _lifetimeCancellation.Token);
            await RefreshManagedResourcesAsync(_lifetimeCancellation.Token);
        }
        catch (Exception exception)
        {
            check.IsChecked = dictionary.Enabled;
            DictionaryResultText.Text = UiText.Localize(exception.Message);
        }
        finally { check.IsEnabled = true; }
    }

    private async Task LookupSettingsDictionaryAsync()
    {
        SettingsDictionaryEntries.SetEntries([]);
        var term = DictionaryTestBox.Text?.Trim() ?? string.Empty;
        if (term.Length == 0)
        {
            DictionaryResultText.Text = T("请输入要查询的词条。");
            return;
        }

        var entries = await _dictionaryService.LookupAsync(term, _lifetimeCancellation.Token);
        DictionaryResultText.Text = entries.Count == 0
            ? T("没有找到“{0}”。", term)
            : string.Empty;
        SettingsDictionaryEntries.SetEntries(entries);
        SettingsDictionaryEntries.TermRequested -= SettingsDictionaryTermRequested;
        SettingsDictionaryEntries.TermRequested += SettingsDictionaryTermRequested;
    }

    private async void SettingsDictionaryTermRequested(object? sender, string term)
    {
        DictionaryTestBox.Text = term;
        await LookupSettingsDictionaryAsync();
    }

    private async void DictionaryTestButton_Click(object? sender, RoutedEventArgs e) => await LookupSettingsDictionaryAsync();

    private async void DictionaryTestBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await LookupSettingsDictionaryAsync();
    }

    private async void BrowseCalibreButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = T("选择 Calibre ebook-convert"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Calibre ebook-convert") { Patterns = ["ebook-convert", "ebook-convert.exe"] }]
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path)) CalibrePathBox.Text = path;
    }

    private async void InstallCalibreButton_Click(object? sender, RoutedEventArgs e) =>
        await RunCalibreSetupAsync(installPlugin: false);

    private async void InstallKfxInputButton_Click(object? sender, RoutedEventArgs e) =>
        await RunCalibreSetupAsync(installPlugin: true);

    private async Task RunCalibreSetupAsync(
        bool installPlugin,
        Action<CalibreSetupProgress>? progressSink = null)
    {
        if (_calibreSetupBusy) return;
        if (NetworkEnabledCheck.IsChecked == false)
        {
            CalibreSetupStatusText.Text = T("请先开启“允许网络功能”。");
            return;
        }

        _calibreSetupBusy = true;
        InstallCalibreButton.IsEnabled = false;
        InstallKfxInputButton.IsEnabled = false;
        CalibreSetupProgressBar.IsVisible = true;
        CalibreSetupProgressBar.IsIndeterminate = true;
        CalibreSetupProgressBar.Value = 0;
        CalibreSetupPercentageText.Text = "—";
        var progress = new Progress<CalibreSetupProgress>(value =>
        {
            CalibreSetupStatusText.Text = UiText.Localize(value.Message);
            CalibreSetupProgressBar.IsIndeterminate = value.Percentage is null;
            if (value.Percentage is { } percentage) CalibreSetupProgressBar.Value = percentage;
            CalibreSetupPercentageText.Text = value.Percentage is { } displayedPercentage
                ? $"{displayedPercentage:0}%" : "—";
            progressSink?.Invoke(value);
        });

        var setupFailed = false;
        try
        {
            using var setup = new CalibreSetupService(proxyAddress: NetworkProxyBox.Text);
            if (installPlugin)
            {
                var executable = await setup.InstallKfxInputAsync(
                    CalibrePathBox.Text,
                    progress,
                    _lifetimeCancellation.Token);
                CalibrePathBox.Text = executable;
                CalibreSetupStatusText.Text = T("KFX Input 已安装，可以转换无 DRM 的 KFX 文件。");
            }
            else
            {
                var result = await setup.InstallCalibreAsync(progress, _lifetimeCancellation.Token);
                CalibrePathBox.Text = result.ExecutablePath;
                CalibreSetupStatusText.Text = UiText.Localize(result.Message);
                // KFX conversion depends on the Input plugin, so a fresh
                // Calibre install includes it instead of leaving a second
                // manual step. A plugin failure keeps the Calibre result.
                try
                {
                    await setup.InstallKfxInputAsync(
                        result.ExecutablePath,
                        progress,
                        _lifetimeCancellation.Token);
                    CalibreSetupStatusText.Text =
                        UiText.Localize(result.Message) + " · "
                        + T("KFX Input 已安装，可以转换无 DRM 的 KFX 文件。");
                }
                catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception pluginException)
                {
                    CalibreSetupStatusText.Text =
                        UiText.Localize(result.Message) + " · "
                        + UiText.Localize(pluginException.Message);
                }
            }
            await SaveAppSettingsCoreAsync();
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            CalibreSetupStatusText.Text = T("安装已取消。");
        }
        catch (Exception exception)
        {
            setupFailed = true;
            CalibreSetupStatusText.Text = T("安装失败：{0}", UiText.Localize(exception.Message));
        }
        finally
        {
            _calibreSetupBusy = false;
            CalibreSetupProgressBar.IsVisible = false;
            CalibreSetupProgressBar.IsIndeterminate = false;
            UpdateCalibreDetectionStatus(updateKfxStatusText: !setupFailed);
        }
    }

    private void OpenDataDirectoryButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _paths.EnsureDirectories();
            Process.Start(new ProcessStartInfo { FileName = _paths.Data, UseShellExecute = true });
        }
        catch (Exception exception) { ShowSettingsCapsule(T("无法打开数据目录：{0}", UiText.Localize(exception.Message)), 4000); }
    }

    private void KindleEmailGuideLink_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://bookfere.com/post/3.html") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowSettingsCapsule(T("无法打开链接：{0}", UiText.Localize(exception.Message)), 4000);
        }
    }

    private Control? _legalDocumentOpener;

    private void UserAgreementButton_Click(object? sender, RoutedEventArgs e) =>
        ShowLegalDocumentOverlay(LegalDocumentKind.UserAgreement, sender as Control);

    private void PrivacyPolicyButton_Click(object? sender, RoutedEventArgs e) =>
        ShowLegalDocumentOverlay(LegalDocumentKind.PrivacyPolicy, sender as Control);

    private void ShowLegalDocumentOverlay(LegalDocumentKind kind, Control? opener)
    {
        var document = LegalDocuments.GetDocument(kind);
        _legalDocumentOpener = opener;
        LegalTitleText.Text = document.Title;
        LegalDateText.Text = document.EffectiveDate;
        LegalSummaryText.Text = document.Summary;

        LegalSectionsPanel.Children.Clear();
        foreach (var block in document.Blocks)
        {
            LegalSectionsPanel.Children.Add(new SelectableTextBlock
            {
                Text = block.Text,
                Margin = block.IsHeading ? new Thickness(0, 8, 0, 0) : default,
                FontSize = block.IsHeading ? 15 : 13,
                FontWeight = block.IsHeading ? FontWeight.SemiBold : FontWeight.Normal,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap
            });
        }

        LegalScrollViewer.ScrollToHome();
        ShowOverlay(LegalOverlay);
        LegalCloseButton.Focus();
    }

    private void LegalCloseButton_Click(object? sender, RoutedEventArgs e) => CloseLegalOverlay();

    private void LegalOverlay_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseLegalOverlay();
    }

    private void CloseLegalOverlay()
    {
        LegalOverlay.IsVisible = false;
        _legalDocumentOpener?.Focus();
        _legalDocumentOpener = null;
    }

    private void AboutDeveloperButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/kingstacker") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowSettingsCapsule(UiText.Localize(exception.Message), 4000);
        }
    }

    private void KindleEmailCalibreGuideLink_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://bookfere.com/post/11.html") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowSettingsCapsule(T("无法打开链接：{0}", UiText.Localize(exception.Message)), 4000);
        }
    }
}
