using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

public partial class MainWindow
{
    private bool _onboardingUpdatingLanguage;
    private bool _onboardingSaving;
    private bool _onboardingInstallingCalibre;
    private bool _onboardingInstallingTts;
    private bool _onboardingSetupRunning;
    private readonly OnboardingInstallationCoordinator _onboardingInstallations = new();

    private async Task<bool> InstallOnboardingCalibreAsync()
    {
        if (_onboardingInstallingCalibre || _onboardingInstallingTts || _calibreSetupBusy) return false;
        _onboardingInstallingCalibre = true;
        _calibreSetupBusy = true;
        OnboardingCalibreProgress.IsVisible = true;
        OnboardingCalibreProgress.IsIndeterminate = true;
        OnboardingCalibreStatus.IsVisible = true;
        OnboardingCalibreStatus.Text = UiText.Get("正在检查 Calibre 和 KFX Input");
        var progress = new Progress<CalibreSetupProgress>(value =>
        {
            if (!_onboardingInstallingCalibre) return;
            OnboardingCalibreStatus.Text = UiText.Localize(value.Message);
            OnboardingCalibreProgress.IsIndeterminate = value.Percentage is null;
            if (value.Percentage is { } percentage) OnboardingCalibreProgress.Value = percentage;
        });
        try
        {
            using var setup = new CalibreSetupService(proxyAddress: NetworkProxyBox.Text);
            var executable = setup.LocateCalibre(CalibrePathBox.Text);
            if (executable is null)
                executable = (await setup.InstallCalibreAsync(progress, _lifetimeCancellation.Token)).ExecutablePath;
            if (!await setup.IsKfxInputInstalledAsync(executable, _lifetimeCancellation.Token))
                executable = await setup.InstallKfxInputAsync(executable, progress, _lifetimeCancellation.Token);
            if (setup.LocateCalibre(executable) is null ||
                !await setup.IsKfxInputInstalledAsync(executable, _lifetimeCancellation.Token))
                throw new InvalidOperationException(UiText.Get("组件验证失败"));
            CalibrePathBox.Text = executable;
            _appSettings = _appSettings with { CalibrePath = executable };
            await _appSettingsStore.SaveAsync(_appSettings, _lifetimeCancellation.Token);
            OnboardingCalibreStatus.Text = GetOnboardingResource("Ui.Onboarding.CalibreDone", "Calibre 和 KFX Input 插件均已安装并验证");
            return true;
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            OnboardingCalibreStatus.Text = string.Format(GetOnboardingResource("Ui.Onboarding.CalibreFailed", "安装失败，请点击“下一步”重试，或取消勾选后继续：{0}"), UiText.Localize(exception.Message));
            return false;
        }
        finally
        {
            _onboardingInstallingCalibre = false;
            _calibreSetupBusy = false;
            OnboardingCalibreProgress.IsVisible = false;
            UpdateCalibreDetectionStatus();
        }
    }

    private void UpdateLocalTtsOnboardingTexts()
    {
        if (_readerTts.EngineId != LocalSystemTtsEngine.ProviderId) return;
        var values = new Dictionary<string, string>
        {
            ["TtsPrompt"] = UiText.Get("启用听书（系统本地语音）"),
            ["TtsHelp"] = UiText.Get("使用已安装的系统语音，离线朗读，正文不上传"),
            ["TtsYes"] = UiText.Get("是，检查本地语音"),
            ["TtsNo"] = UiText.Get("暂不检查"),
            ["TtsSkipped"] = UiText.Get("打开听书时可检查本地语音"),
            ["TtsDone"] = UiText.Get("本地语音已就绪"),
            ["TtsFailed"] = UiText.Get("请检查系统语音设置后重试：{0}"),
            ["TtsInstallLater"] = UiText.Get("缺少语音时，请先在系统设置中安装所需语音")
        };
        foreach (var (key, value) in values) Resources["Ui.Onboarding." + key] = value;
    }

    private async Task<bool> InstallOnboardingTtsAsync()
    {
        if (_onboardingInstallingTts || _onboardingInstallingCalibre || _calibreSetupBusy)
            return false;
        _onboardingInstallingTts = true;
        OnboardingTtsProgress.IsVisible = true;
        OnboardingTtsProgress.IsIndeterminate = true;
        OnboardingTtsProgress.Value = 0;
        OnboardingTtsStatus.IsVisible = true;
        OnboardingTtsStatus.Text = GetOnboardingResource(
            "Ui.Onboarding.TtsChecking",
            "正在检查听书组件");
        var progress = new Progress<TtsSetupProgress>(value =>
        {
            if (!_onboardingInstallingTts) return;
            OnboardingTtsStatus.Text = UiText.Localize(value.Message);
            OnboardingTtsProgress.IsIndeterminate = value.Percentage is null;
            if (value.Percentage is { } percentage) OnboardingTtsProgress.Value = percentage;
        });
        try
        {
            var availability = await _readerTts.EnsureEnvironmentReadyAsync(
                progress,
                _lifetimeCancellation.Token);
            if (!availability.IsAvailable)
                throw new InvalidOperationException(
                    availability.Message ?? "听书组件安装失败。");

            _readerTtsEnvironmentChecked = true;
            _readerTtsNotice = null;
            OnboardingTtsStatus.Text = GetOnboardingResource(
                "Ui.Onboarding.TtsDone",
                "听书组件已安装并验证");
            return true;
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            _readerTtsNotice = T(
                "自动准备听书环境失败：{0}",
                UiText.Localize(exception.Message));
            OnboardingTtsStatus.Text = string.Format(
                GetOnboardingResource(
                    "Ui.Onboarding.TtsFailed",
                    "安装失败，请点击“下一步”重试，或取消勾选后继续：{0}"),
                UiText.Localize(exception.Message));
            return false;
        }
        finally
        {
            _onboardingInstallingTts = false;
            OnboardingTtsProgress.IsVisible = false;
            UpdateReaderTtsUi();
        }
    }
    private bool _onboardingDisclaimerAccepted;
    private int _onboardingStep;
    private (double Width, double Height, double MinWidth, double MinHeight,
        bool CanResize)? _onboardingWindowLayout;

    private void UseOnboardingWindowLayout()
    {
        if (_onboardingWindowLayout is not null) return;
        _onboardingWindowLayout = (Width, Height, MinWidth, MinHeight, CanResize);
        WindowState = WindowState.Normal;
        MinWidth = 0;
        MinHeight = 0;
        CanResize = false;
        var screen = Screens.ScreenFromWindow(this);
        var scale = screen?.Scaling ?? 1;
        Width = Math.Min(760, (screen?.WorkingArea.Width ?? 760 * scale) / scale);
        Height = Math.Min(576, (screen?.WorkingArea.Height ?? 576 * scale) / scale);
        if (screen is not null)
            Position = new PixelPoint(
                screen.WorkingArea.X + (int)((screen.WorkingArea.Width - Width * scale) / 2),
                screen.WorkingArea.Y + (int)((screen.WorkingArea.Height - Height * scale) / 2));
    }

    private void RestoreMainWindowLayout()
    {
        if (_onboardingWindowLayout is not { } layout) return;
        _onboardingWindowLayout = null;
        var goldenRatio = (1 + Math.Sqrt(5)) / 2;
        var screen = Screens.ScreenFromWindow(this);
        var scale = screen?.Scaling ?? 1;
        var width = Math.Max(layout.Width, Math.Max(layout.MinWidth, layout.MinHeight * goldenRatio));
        if (screen is not null)
            width = Math.Min(width, Math.Min(screen.WorkingArea.Width / scale,
                screen.WorkingArea.Height / scale * goldenRatio));
        var height = width / goldenRatio;
        WindowState = WindowState.Normal;
        CanResize = layout.CanResize;
        MinWidth = Math.Min(layout.MinWidth, width);
        MinHeight = Math.Min(layout.MinHeight, height);
        Width = width;
        Height = height;
        if (screen is not null)
            Position = new PixelPoint(
                screen.WorkingArea.X + (int)Math.Round((screen.WorkingArea.Width - width * scale) / 2),
                screen.WorkingArea.Y + (int)Math.Round((screen.WorkingArea.Height - height * scale) / 2));
    }

    private void OnboardingHeader_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void ShowOnboardingIfNeeded()
    {
        if (_appSettings.OnboardingCompleted) return;
        UseOnboardingWindowLayout();

        _onboardingStep = 1;
        _onboardingDisclaimerAccepted = false;
        _onboardingUpdatingLanguage = true;
        try
        {
            SelectLanguageItem(OnboardingLanguageBox, UiText.CurrentLanguage);
        }
        finally
        {
            _onboardingUpdatingLanguage = false;
        }

        OnboardingDisclaimerCheckBox.IsChecked = false;
        OnboardingDisclaimerStatusText.IsVisible = false;
        OnboardingTtsStatus.IsVisible = false;
        OnboardingTtsProgress.IsVisible = false;
        UpdateOnboardingLanguageLabels();
        UpdateOnboardingPage();
        OnboardingOverlay.IsVisible = true;
        OnboardingOverlay.Opacity = 1;
        OnboardingLanguageBox.Focus();
    }

    private void UpdateOnboardingPage()
    {
        var isWelcome = _onboardingStep == 1;
        var isDisclaimer = _onboardingStep == 2;
        OnboardingWelcomePage.IsVisible = isWelcome;
        OnboardingDisclaimerPage.IsVisible = isDisclaimer;
        OnboardingStepText.Text = $"{_onboardingStep} / 2";
        OnboardingBackButton.IsVisible = !isWelcome;
        OnboardingNextButton.IsVisible = isWelcome;
        OnboardingNextButton.IsEnabled = !_onboardingSaving && !_onboardingSetupRunning;
        OnboardingFinishButton.IsVisible = isDisclaimer;
        OnboardingDisclaimerStatusText.IsVisible = false;

        if (isWelcome)
            OnboardingLanguageBox.Focus();
        else
            OnboardingDisclaimerCheckBox.Focus();
    }

    private void RefreshOnboardingLocalizedChoices()
    {
        if (!OnboardingOverlay.IsVisible) return;
        UpdateOnboardingLanguageLabels();
    }

    private void UpdateOnboardingLanguageLabels()
    {
        UpdateLocalTtsOnboardingTexts();
    }

    private string GetOnboardingResource(string key, string fallback)
    {
        if (Resources.TryGetResource(key, ActualThemeVariant, out var localValue) && localValue is not null)
            return localValue.ToString() ?? fallback;
        if (Application.Current?.TryGetResource(
                key,
                Application.Current.ActualThemeVariant,
                out var value) == true
            && value is not null)
        {
            return value.ToString() ?? fallback;
        }

        return fallback;
    }

    private void OnboardingLanguageBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_onboardingUpdatingLanguage
            || OnboardingLanguageBox is null
            || OnboardingLanguageBox.SelectedItem is not ComboBoxItem { Tag: string language })
        {
            return;
        }

        var normalized = UiText.NormalizeLanguage(language);
        if (Application.Current is App app)
            app.ApplyLanguage(normalized);
        _appSettings = AppSettings.Normalize(_appSettings with { UiLanguage = normalized });
        _suppressAppSettingsAutoSave = true;
        try
        {
            SelectLanguageItem(UiLanguageBox, normalized);
        }
        finally
        {
            _suppressAppSettingsAutoSave = false;
        }
        UpdateOnboardingLanguageLabels();
        RefreshOnboardingLocalizedChoices();
    }

    private void OnboardingDisclaimerCheckBox_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        _onboardingDisclaimerAccepted = sender is CheckBox { IsChecked: true };
        if (OnboardingDisclaimerStatusText is not null)
            OnboardingDisclaimerStatusText.IsVisible = false;
    }

    private async void OnboardingNextButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_onboardingSetupRunning || _onboardingInstallingCalibre || _onboardingInstallingTts) return;
        if (_onboardingStep == 1)
        {
            _onboardingSetupRunning = true;
            OnboardingNextButton.IsEnabled = false;
            OnboardingLanguageBox.IsEnabled = false;
            OnboardingInstallCalibreCheckBox.IsEnabled = false;
            OnboardingInstallTtsCheckBox.IsEnabled = false;
            try
            {
                if (await _onboardingInstallations.PrepareAsync(
                        OnboardingInstallCalibreCheckBox.IsChecked == true,
                        OnboardingInstallTtsCheckBox.IsChecked == true,
                        InstallOnboardingCalibreAsync,
                        InstallOnboardingTtsAsync))
                {
                    _onboardingStep = 2;
                    UpdateOnboardingPage();
                }
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested) { }
            finally
            {
                _onboardingSetupRunning = false;
                OnboardingNextButton.IsEnabled = !_onboardingSaving;
                OnboardingLanguageBox.IsEnabled = true;
                OnboardingInstallCalibreCheckBox.IsEnabled = true;
                OnboardingInstallTtsCheckBox.IsEnabled = true;
            }
        }
    }

    private void OnboardingBackButton_Click(object? sender, RoutedEventArgs e)
    {
        _onboardingStep = Math.Max(1, _onboardingStep - 1);
        UpdateOnboardingPage();
        if (_onboardingStep == 1)
            OnboardingLanguageBox.Focus();
        else
            OnboardingDisclaimerCheckBox.Focus();
    }

    private async void OnboardingFinishButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!_onboardingDisclaimerAccepted)
        {
            OnboardingDisclaimerStatusText.IsVisible = true;
            OnboardingDisclaimerCheckBox.Focus();
            return;
        }

        await CompleteOnboardingAsync();
    }

    private async Task CompleteOnboardingAsync()
    {
        if (_onboardingSaving || _onboardingSetupRunning || _onboardingInstallingCalibre || _onboardingInstallingTts) return;
        _onboardingSaving = true;
        OnboardingBackButton.IsEnabled = false;
        OnboardingFinishButton.IsEnabled = false;
        OnboardingNextButton.IsEnabled = false;

        try
        {
            _appSettings = AppSettings.Normalize(_appSettings with
            {
                OnboardingCompleted = true,
                DeferTtsInstallationUntilUse = OnboardingInstallTtsCheckBox.IsChecked != true
            });
            await _appSettingsStore.SaveAsync(_appSettings, _lifetimeCancellation.Token);

            // A skipped or skipped-by-default setup stays available: opening
            // read-aloud later installs the components on demand.
            if (!_readerTts.IsAvailable)
            {
                _readerTtsNotice = GetOnboardingResource(
                    "Ui.Onboarding.TtsInstallLater",
                    "听书组件尚未安装，打开听书时会自动安装。");
                UpdateReaderTtsUi();
            }

            _suppressAppSettingsAutoSave = true;
            try
            {
                SelectLanguageItem(UiLanguageBox, UiText.CurrentLanguage);
            }
            finally
            {
                _suppressAppSettingsAutoSave = false;
            }

            OnboardingOverlay.IsVisible = false;
            RestoreMainWindowLayout();
            LibraryRoot.IsVisible = true;
            UpdateLibraryUi();
            StartAutomaticUpdateCheck();
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ShowSettingsCapsule(T("保存失败：{0}", UiText.Localize(exception.Message)), 4000);
        }
        finally
        {
            _onboardingSaving = false;
            OnboardingBackButton.IsEnabled = true;
            OnboardingFinishButton.IsEnabled = true;
            OnboardingNextButton.IsEnabled = !_onboardingSaving;
        }
    }

    private void OnboardingOverlay_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_onboardingSetupRunning || _onboardingInstallingCalibre || _onboardingInstallingTts) { e.Handled = true; return; }
        if (e.Key == Key.Escape && _onboardingStep > 1)
        {
            e.Handled = true;
            _onboardingStep--;
            UpdateOnboardingPage();
            if (_onboardingStep == 1)
                OnboardingLanguageBox.Focus();
            else
                OnboardingDisclaimerCheckBox.Focus();
        }
    }
}

internal sealed class OnboardingInstallationCoordinator
{
    private bool _calibreReady;
    private bool _ttsReady;

    public async Task<bool> PrepareAsync(
        bool installCalibre,
        bool installTts,
        Func<Task<bool>> prepareCalibre,
        Func<Task<bool>> prepareTts)
    {
        if (installCalibre && !_calibreReady)
            _calibreReady = await prepareCalibre();
        if (installTts && !_ttsReady)
            _ttsReady = await prepareTts();
        return (!installCalibre || _calibreReady) && (!installTts || _ttsReady);
    }
}
