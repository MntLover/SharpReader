using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed class SettingsTestApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Libzora.App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .UseSkia();
}

public sealed class SettingsUiSession : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(SettingsTestApplication));
    public void Dispose() => Session.Dispose();
}

[CollectionDefinition("Settings UI", DisableParallelization = true)]
public sealed class SettingsUiCollection : ICollectionFixture<SettingsUiSession>;

[Collection("Settings UI")]
[Trait("Category", "Slow")]
public sealed partial class SettingsTests(SettingsUiSession session)
{
    [Fact]
    public Task FirstRunShowsWelcomeThenDisclaimer() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = false,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false
        });

        var overlay = scope.Get<Grid>("OnboardingOverlay");
        await Until(() => overlay.IsVisible);

        Assert.True(scope.Get<Grid>("OnboardingWelcomePage").IsVisible);
        Assert.False(scope.Get<Grid>("OnboardingDisclaimerPage").IsVisible);
        Assert.Equal("1 / 2", scope.Get<TextBlock>("OnboardingStepText").Text);

        scope.Get<CheckBox>("OnboardingInstallCalibreCheckBox").IsChecked = false;
        scope.Get<CheckBox>("OnboardingInstallTtsCheckBox").IsChecked = false;
        scope.Get<Button>("OnboardingNextButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.False(scope.Get<Grid>("OnboardingWelcomePage").IsVisible);
        Assert.True(scope.Get<Grid>("OnboardingDisclaimerPage").IsVisible);
        Assert.Equal("2 / 2", scope.Get<TextBlock>("OnboardingStepText").Text);

        // The first-run disclaimer offers the same offline legal documents as
        // the About pane, without leaving the setup flow.
        var termsButton = scope.Get<Button>("OnboardingUserAgreementButton");
        var privacyButton = scope.Get<Button>("OnboardingPrivacyPolicyButton");
        Assert.True(termsButton.IsEffectivelyVisible);
        Assert.True(privacyButton.IsEffectivelyVisible);

        termsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.True(scope.Get<Grid>("LegalOverlay").IsVisible);
        Capture(scope.Window, "onboarding-legal-terms");
        var termsTitle = scope.Get<TextBlock>("LegalTitleText").Text;
        Assert.False(string.IsNullOrWhiteSpace(termsTitle));
        scope.Get<Button>("LegalCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.False(scope.Get<Grid>("LegalOverlay").IsVisible);
        Assert.True(scope.Get<Grid>("OnboardingDisclaimerPage").IsVisible);

        privacyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.True(scope.Get<Grid>("LegalOverlay").IsVisible);
        Assert.NotEqual(termsTitle, scope.Get<TextBlock>("LegalTitleText").Text);
        scope.Get<Button>("LegalCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.False(scope.Get<Grid>("LegalOverlay").IsVisible);

        scope.Get<Button>("OnboardingFinishButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(scope.Get<TextBlock>("OnboardingDisclaimerStatusText").IsVisible);
        Assert.True(scope.Get<Grid>("OnboardingDisclaimerPage").IsVisible);

        scope.Get<CheckBox>("OnboardingDisclaimerCheckBox").IsChecked = true;
        scope.Get<Button>("OnboardingFinishButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !overlay.IsVisible);

        Assert.False(scope.Get<Grid>("OnboardingDisclaimerPage").IsEffectivelyVisible);
        Assert.False(overlay.IsVisible);
    });

    [Fact]
    public Task ClosingImmediatelyFlushesPreferencesAndLanguage() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<ToggleSwitch>("GridGalleryDisplayCheck").IsChecked = true;
        scope.Get<ComboBox>("PreferredOpenFormatBox").SelectedIndex = 1;
        var languageBox = scope.Get<ComboBox>("UiLanguageBox");
        languageBox.SelectedItem = languageBox.Items.OfType<ComboBoxItem>()
            .First(item => Equals(item.Tag, "en-US"));
        scope.Get<TextBox>("CalibrePathBox").Text = Path.Combine(scope.Paths.Data, "ebook-convert-test");
        scope.RequestQuit();
        await Until(() => !scope.Window.IsVisible);
        var stored = await new AppSettingsStore(scope.Paths).LoadAsync();
        Assert.True(stored.GridGalleryDisplay);
        Assert.Equal("pdf", stored.PreferredOpenFormat);
        Assert.Equal("en-US", stored.UiLanguage);
        Assert.Equal(Path.Combine(scope.Paths.Data, "ebook-convert-test"), stored.CalibrePath);
    });

    [Fact]
    public Task ClosingDuringStartupStillFlushesEditablePreferences() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Set("_stage3Ready", false);
        scope.Get<ToggleSwitch>("GridGalleryDisplayCheck").IsChecked = true;
        scope.RequestQuit();
        await Until(() => !scope.Window.IsVisible);
        Assert.True((await new AppSettingsStore(scope.Paths).LoadAsync()).GridGalleryDisplay);
    });

    [Fact]
    public Task MacWindowCloseHidesWindowAndQuitFlushesPreferences() => Run(async () =>
    {
        if (!OperatingSystem.IsMacOS()) return;
        await using var scope = await TestWindow.Create();
        var closed = false;
        scope.Window.Closed += (_, _) => closed = true;
        scope.Get<ToggleSwitch>("GridGalleryDisplayCheck").IsChecked = true;

        scope.Window.Close();
        await Until(() => !scope.Window.IsVisible);
        Assert.False(closed);

        scope.Window.Show();
        scope.RequestQuit();
        await Until(() => closed);
        Assert.True((await new AppSettingsStore(scope.Paths).LoadAsync()).GridGalleryDisplay);
    });

    [Fact]
    public Task BookCardIconVisibilitySettingsPersist() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var syncIcon = scope.Get<ToggleSwitch>("ShowSyncStatusIconCheck");
        var presenceIcon = scope.Get<ToggleSwitch>("ShowLibraryPresenceIconCheck");
        Assert.True(syncIcon.IsChecked);
        Assert.True(presenceIcon.IsChecked);

        syncIcon.IsChecked = false;
        presenceIcon.IsChecked = false;
        scope.RequestQuit();
        await Until(() => !scope.Window.IsVisible);

        var stored = await new AppSettingsStore(scope.Paths).LoadAsync();
        Assert.False(stored.ShowSyncStatusIcon);
        Assert.False(stored.ShowLibraryPresenceIcon);
    });

    [Fact]
    public Task RepeatedCloseWaitsForInFlightSaveAndLatestEdits() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        using var lease = await AcquireSettingsWriteLock(scope.Paths);
        scope.Get<ToggleSwitch>("GridGalleryDisplayCheck").IsChecked = true;
        var saving = scope.Call<Task<bool>>("SaveAppSettingsCoreAsync");
        Assert.False(saving.IsCompleted);
        scope.Get<ToggleSwitch>("GridGalleryDisplayCheck").IsChecked = false;
        scope.Get<ComboBox>("PreferredOpenFormatBox").SelectedIndex = 2;
        scope.RequestQuit();
        scope.RequestQuit();
        await Task.Delay(50);
        Assert.True(scope.Window.IsVisible);
        lease.Dispose();
        Assert.True(await saving);
        await Until(() => !scope.Window.IsVisible);
        var stored = await new AppSettingsStore(scope.Paths).LoadAsync();
        Assert.False(stored.GridGalleryDisplay);
        Assert.Equal("azw3", stored.PreferredOpenFormat);
    });

    [Fact]
    public Task FailedPreferenceSaveKeepsWindowOpenAndCanBeRetried() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        Directory.CreateDirectory(scope.Paths.Settings + ".tmp");
        scope.Get<ToggleSwitch>("GridGalleryDisplayCheck").IsChecked = true;
        scope.RequestQuit();
        await Until(() => !scope.Field<bool>("_s3SyncExitInProgress"));
        Assert.True(scope.Window.IsVisible);
        Assert.Contains("保存失败", scope.Get<TextBlock>("SettingsStatusText").Text);
        Directory.Delete(scope.Paths.Settings + ".tmp");
        scope.RequestQuit();
        await Until(() => !scope.Window.IsVisible);
        Assert.True((await new AppSettingsStore(scope.Paths).LoadAsync()).GridGalleryDisplay);
    });

    [Fact]
    public Task S3ChangesAreDraftsUntilExplicitSaveAndSurviveNavigationAndRefresh() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(initialSyncSettings: new S3SyncSettings { EncryptionKey = "test-sync-key" });
        var original = await scope.Sync.LoadSettingsAsync();
        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        scope.Get<ToggleSwitch>("S3SyncEnabledCheck").IsChecked = true;
        scope.Get<ToggleSwitch>("S3AutomaticSyncCheck").IsChecked = false;
        scope.Get<ToggleSwitch>("S3DownloadBookFilesCheck").IsChecked = true;
        scope.Get<TextBox>("S3AccessKeyBox").Text = "test-access";
        scope.Get<TextBox>("S3SecretKeyBox").Text = "test-secret";
        scope.Get<TextBox>("S3BucketBox").Text = "test-bucket";
        Assert.Equal(original.Settings, (await scope.Sync.LoadSettingsAsync()).Settings);
        Assert.True(scope.Get<Button>("S3SaveSettingsButton").IsEnabled);
        Assert.False(scope.Get<Button>("S3SyncNowButton").IsEnabled);
        scope.Call("ShowSettingsSection", "Library");
        await scope.Call<Task>("RefreshSettingsAfterS3SyncAsync", CancellationToken.None);
        scope.Call("ShowSettingsSection", "Data");
        Assert.Equal("test-bucket", scope.Get<TextBox>("S3BucketBox").Text);
        Assert.True(scope.Get<ToggleSwitch>("S3SyncEnabledCheck").IsChecked);
        Assert.False(await scope.Call<Task<bool>>("RunS3SyncAsync", false, CancellationToken.None));
        Assert.Equal(original.Settings, (await scope.Sync.LoadSettingsAsync()).Settings);
        Assert.True(await scope.Call<Task<bool>>("SaveS3SyncSettingsFromControlsAsync", true, CancellationToken.None));
        var saved = await scope.Sync.LoadSettingsAsync();
        Assert.True(saved.Settings.Enabled);
        Assert.True(saved.Settings.DownloadBookFilesOnSync);
        Assert.Equal("test-bucket", saved.Settings.Bucket);
        scope.Get<TextBox>("S3BucketBox").Text = "discard-me";
        scope.Call("S3DiscardSettingsButton_Click", null, new RoutedEventArgs());
        Assert.Equal("test-bucket", scope.Get<TextBox>("S3BucketBox").Text);
        Assert.False(scope.Get<Button>("S3SaveSettingsButton").IsEnabled);
    });

    [Fact]
    public Task WebDavChoicePersistsWithoutLosingS3AndDraftsDoNotChangeSavedProvider() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(initialSyncSettings: new S3SyncSettings { EncryptionKey = "test-sync-key" });
        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        scope.Get<ToggleSwitch>("S3SyncEnabledCheck").IsChecked = true;
        scope.Get<ToggleSwitch>("S3AutomaticSyncCheck").IsChecked = false;
        scope.Get<TextBox>("S3EndpointBox").Text = "https://s3.example.test";
        scope.Get<TextBox>("S3AccessKeyBox").Text = "keep-access";
        scope.Get<TextBox>("S3SecretKeyBox").Text = "keep-secret";
        scope.Get<TextBox>("S3BucketBox").Text = "keep-bucket";
        Assert.True(await scope.Call<Task<bool>>("SaveS3SyncSettingsFromControlsAsync", true, CancellationToken.None));
        scope.Set("_lastS3SyncAt", DateTimeOffset.UtcNow);

        scope.Get<ComboBox>("SyncProviderBox").SelectedIndex = (int)SyncProvider.WebDav;
        Assert.False(scope.Get<Control>("S3ConnectionPanel").IsVisible);
        Assert.True(scope.Get<Control>("WebDavConnectionPanel").IsVisible);
        Assert.False(scope.Get<Control>("S3RegionRow").IsVisible);
        Assert.False(scope.Get<Control>("S3PathStyleCheck").IsVisible);
        scope.Get<TextBox>("WebDavEndpointBox").Text = "https://dav.example.test/dav/";
        scope.Get<TextBox>("WebDavUsernameBox").Text = "webdav-user";
        scope.Get<TextBox>("WebDavPasswordBox").Text = " webdav-password ";
        Assert.Equal(SyncProvider.S3, (await scope.Sync.LoadSettingsAsync()).Settings.Provider);
        Assert.False(scope.Get<Button>("S3SyncNowButton").IsEnabled);
        Assert.False(await scope.Call<Task<bool>>("RunS3SyncAsync", false, CancellationToken.None));
        Assert.True(await scope.Call<Task<bool>>("SaveS3SyncSettingsFromControlsAsync", true, CancellationToken.None));
        var saved = await scope.Sync.LoadSettingsAsync();
        Assert.Equal(SyncProvider.WebDav, saved.Settings.Provider);
        Assert.Equal("keep-secret", saved.Settings.SecretKey);
        Assert.Equal("keep-bucket", saved.Settings.Bucket);
        Assert.Equal("https://dav.example.test/dav", saved.Settings.WebDavEndpoint);
        Assert.Equal(" webdav-password ", saved.Settings.WebDavPassword);
        Assert.True(scope.Get<Button>("S3SyncNowButton").IsEnabled);
        Assert.Null(scope.Field<DateTimeOffset?>("_lastS3SyncAt"));
        Assert.Contains("WebDAV", scope.Call<string>("BuildS3SyncIndicatorTooltip"));

        scope.Get<ComboBox>("SyncProviderBox").SelectedIndex = (int)SyncProvider.S3;
        Assert.Equal("keep-secret", scope.Get<TextBox>("S3SecretKeyBox").Text);
        scope.Call("S3DiscardSettingsButton_Click", null, new RoutedEventArgs());
        Assert.Equal((int)SyncProvider.WebDav, scope.Get<ComboBox>("SyncProviderBox").SelectedIndex);
        Assert.Equal(" webdav-password ", scope.Get<TextBox>("WebDavPasswordBox").Text);

        // Startup, exit and timer sync all share this readiness predicate.
        var app = scope.Field<AppSettings>("_appSettings");
        scope.Set("_appSettings", app with { NetworkEnabled = true });
        scope.Set("_s3SyncStoredSettings", saved with { Settings = saved.Settings with { AutomaticSyncEnabled = true } });
        Assert.True(scope.Call<bool>("IsAutomaticS3SyncReady"));
        scope.Set("_appSettings", app);
        scope.Set("_s3SyncStoredSettings", saved);
    });

    [Fact]
    public Task ChangingProviderCancelsAnOutdatedConnectionTest() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        using var pending = new CancellationTokenSource();
        scope.Set("_s3TestConnectionCancellation", pending);
        scope.Get<ComboBox>("SyncProviderBox").SelectedIndex = (int)SyncProvider.WebDav;
        Assert.True(pending.IsCancellationRequested);
        scope.Set("_s3TestConnectionCancellation", null!);
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task WebDavLayoutAndActionsRemainAccessibleAtSmallWindowSize(string language) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1024;
        scope.Window.Height = 664;
        ((Libzora.App)Application.Current!).ApplyLanguage(language);
        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        scope.Get<ComboBox>("SyncProviderBox").SelectedIndex = (int)SyncProvider.WebDav;
        await Render();
        Assert.Equal(language == "en-US" ? "Cloud sync" : "云端同步", scope.Get<Expander>("SettingsS3Expander").Header);
        Assert.Equal(language == "en-US" ? "Sync method" : "同步方式",
            ControlAutomationPeer.CreatePeerForElement(scope.Get<Control>("SyncProviderBox"))!.GetName());
        foreach (var name in new[] { "WebDavEndpointBox", "WebDavUsernameBox", "WebDavPasswordBox", "S3SaveSettingsButton", "S3TestConnectionButton" })
        {
            var control = scope.Get<Control>(name);
            Assert.True(control.IsEffectivelyVisible, name);
            Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(control)!.GetName()), name);
        }
        Assert.False(scope.Get<Control>("S3EndpointBox").IsEffectivelyVisible);
        AssertWithinWindow(scope.Get<Button>("S3SaveSettingsButton"), scope.Window);
        Capture(scope.Window, $"{language}-1024-webdav");
        scope.Get<TextBox>("WebDavPasswordBox").BringIntoView();
        await Render();
        var viewport = scope.Get<ScrollViewer>("SettingsScrollViewer");
        foreach (var name in new[] { "WebDavEndpointBox", "WebDavUsernameBox", "WebDavPasswordBox" })
        {
            var control = scope.Get<Control>(name);
            var position = control.TranslatePoint(default, viewport)!.Value;
            Assert.True(position.Y >= 0 && position.Y + control.Bounds.Height <= viewport.Bounds.Height + 1, name);
        }
        Capture(scope.Window, $"{language}-1024-webdav-connection");
        scope.Get<Expander>("SettingsS3AdvancedExpander").IsExpanded = true;
        scope.Get<ScrollViewer>("SettingsScrollViewer").Offset = new Vector(0, 10000);
        await Render();
        Assert.False(scope.Get<Control>("S3RegionBox").IsEffectivelyVisible);
        AssertWithinWindow(scope.Get<Button>("S3SaveSettingsButton"), scope.Window);
        Capture(scope.Window, $"{language}-1024-webdav-bottom");
    });

    [Fact]
    public Task S3SaveDoesNotOverwriteAnEditMadeDuringDiskWrite() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        using var lease = await AcquireSettingsWriteLock(scope.Paths);
        scope.Get<TextBox>("S3BucketBox").Text = "first-draft";
        var saving = scope.Call<Task<bool>>("SaveS3SyncSettingsFromControlsAsync", true, CancellationToken.None);
        scope.Get<TextBox>("S3BucketBox").Text = "next-draft";
        lease.Dispose();
        Assert.True(await saving);
        Assert.Equal("first-draft", (await scope.Sync.LoadSettingsAsync()).Settings.Bucket);
        Assert.Equal("next-draft", scope.Get<TextBox>("S3BucketBox").Text);
        Assert.True(scope.Get<Button>("S3SaveSettingsButton").IsEnabled);
    });

    [Fact]
    public Task ClosingWithS3DraftOffersReturnOrDiscardWithoutSavingIt() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<TextBox>("S3BucketBox").Text = "unsaved-bucket";
        scope.RequestQuit();
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.RequestQuit();
        Assert.True(scope.Window.IsVisible);
        scope.Call("ConfirmationCancelButton_Click", null, new RoutedEventArgs());
        await Until(() => !scope.Field<bool>("_s3SyncExitInProgress"));
        Assert.Equal("unsaved-bucket", scope.Get<TextBox>("S3BucketBox").Text);
        scope.RequestQuit();
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Call("ConfirmationOkButton_Click", null, new RoutedEventArgs());
        await Until(() => !scope.Window.IsVisible);
        Assert.NotEqual("unsaved-bucket", (await scope.Sync.LoadSettingsAsync()).Settings.Bucket);
    });

    [Fact]
    public Task TabSkipsInactiveCategoriesAndCollapsedForms() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        // Exercise a form whose template has already been created, as well as
        // the other forms that have never been expanded.
        scope.Get<Expander>("SettingsS3AdvancedExpander").IsExpanded = true;
        await Render();
        scope.Get<Expander>("SettingsS3AdvancedExpander").IsExpanded = false;
        await Render();
        scope.Get<Button>("SettingsDataButton").Focus();
        for (var index = 0; index < 60; index++)
        {
            scope.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            scope.Window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.IsAssignableFrom<Control>(scope.Window.FocusManager!.GetFocusedElement());
            var focused = (Control)scope.Window.FocusManager.GetFocusedElement()!;
            Assert.True(focused.IsEffectivelyVisible, $"Hidden focus: {focused.Name}");
        }
        Assert.False(scope.Get<Control>("S3EncryptionKeyBox").IsEffectivelyVisible);
        Assert.False(scope.Get<Control>("S3RegionBox").IsEffectivelyVisible);
        scope.Get<Expander>("SettingsS3Expander").IsExpanded = false;
        await Render();
        Assert.False(scope.Get<Control>("S3EndpointBox").IsEffectivelyEnabled);
        await Until(() => !scope.Get<Control>("S3EndpointBox").IsEffectivelyVisible);
        Assert.False(scope.Get<Control>("S3EndpointBox").IsEffectivelyVisible);
        Assert.False(scope.Get<Control>("S3SaveSettingsButton").IsEffectivelyVisible);
    });

    [Fact]
    public Task ServiceShortcutsOpenTheirCategoryAndPreserveDrafts() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1024;
        scope.Window.Height = 664;
        scope.Call("ReaderAiSettingsButton_Click", null, new RoutedEventArgs());
        await Until(() => scope.Field<bool>("_mainReaderAiSettingsLoaded"));
        await Render();
        Assert.True(scope.Get<Control>("SettingsReadingSection").IsEffectivelyVisible);
        scope.Get<TextBox>("MainReaderAiBaseUrlBox").Text = "https://draft.example.test";
        Capture(scope.Window, "zh-CN-1024-ai");
        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        await Render();
        scope.Get<Button>("S3TestConnectionButton").Focus();
        scope.Call("ShowSettingsSection", "Reading");
        scope.Call("ReaderAiSettingsButton_Click", null, new RoutedEventArgs());
        await Render();
        Assert.Equal("https://draft.example.test", scope.Get<TextBox>("MainReaderAiBaseUrlBox").Text);
    });

    [Fact]
    public Task AboutExposesLegalLinks() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false, GridGalleryDisplay = false
        });
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "About");
        await Render();
        scope.Get<ScrollViewer>("SettingsScrollViewer").ScrollToEnd();
        await Render();
        var terms = scope.Get<Button>("UserAgreementButton");
        Assert.True(terms.IsEffectivelyVisible);
        Assert.Equal("用户协议", terms.Content?.ToString());
        Assert.Equal("隐私政策", scope.Get<Button>("PrivacyPolicyButton").Content?.ToString());
        Capture(scope.Window, "zh-CN-about-legal");
    });

    [Fact]
    public Task AdvancedExposesSoftwareLogExport() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings { UiLanguage = "zh-CN" });
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "Advanced");
        await Render();

        var button = scope.Get<Button>("ExportSoftwareLogsButton");
        Assert.True(button.IsEffectivelyVisible);
        Assert.Equal("导出软件日志", button.Content?.ToString());
        var description = scope.Get<TextBlock>("AboutLogsDescriptionText");
        Assert.False(description.IsVisible);
        var helpTarget = (Control)description.Parent!;
        var help = Assert.IsType<StackPanel>(ToolTip.GetTip(helpTarget));
        ToolTip.SetIsOpen(helpTarget, true);
        try
        {
            await Render();
            var helpText = Assert.IsType<TextBlock>(Assert.Single(help.Children));
            Assert.Contains("导出到本地", helpText.Text);
            Assert.Contains("不会自动上传日志", helpText.Text);
            Assert.DoesNotContain("自动附加", helpText.Text);
            Assert.True(string.IsNullOrEmpty(scope.Get<TextBlock>("AboutLogsStatusText").Text));

            ((Libzora.App)Application.Current!).ApplyLanguage("en-US");
            await Render();
            Assert.Equal("Export software logs", button.Content?.ToString());
            Assert.Contains("locally", helpText.Text);
            Assert.Contains("never uploads logs automatically", helpText.Text);
            Assert.DoesNotContain("attached to feedback", helpText.Text);
        }
        finally
        {
            ToolTip.SetIsOpen(helpTarget, false);
            ((Libzora.App)Application.Current!).ApplyLanguage("zh-CN");
        }
    });

    [Fact]
    public Task SwitchLabelIsClickableAndInputsHaveAccessibleNames() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "Library");
        await Render();
        var toggle = scope.Get<ToggleSwitch>("GridGalleryDisplayCheck");
        var labelPoint = toggle.TranslatePoint(new Point(24, toggle.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseDown(labelPoint, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseUp(labelPoint, MouseButton.Left, RawInputModifiers.None);
        Assert.True(toggle.IsChecked);
        Assert.True(toggle.Bounds.Height >= 44);
        foreach (var name in new[] { "NetworkEnabledCheck", "GridGalleryDisplayCheck", "S3SecretKeyBox",
                     "MainReaderAiApiKeyBox", "PreferredOpenFormatBox" })
            Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(scope.Get<Control>(name))!.GetName()), name);
    });

    [Fact]
    public Task SettingsControlsStayInPlaceWhenWindowWidens() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1294;
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "General");
        await Render();

        var language = scope.Get<ComboBox>("UiLanguageBox");
        var toggle = scope.Get<ToggleSwitch>("NetworkEnabledCheck");
        var thumb = toggle.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "SwitchThumb");
        var languagePosition = language.TranslatePoint(default, scope.Window)!.Value.X;
        var togglePosition = thumb.TranslatePoint(default, scope.Window)!.Value.X;
        var selectorWidth = language.Bounds.Width;

        scope.Window.Width = 1800;
        await Render();
        Assert.Equal(languagePosition, language.TranslatePoint(default, scope.Window)!.Value.X, 1);
        Assert.Equal(togglePosition, thumb.TranslatePoint(default, scope.Window)!.Value.X, 1);
        Assert.Equal(selectorWidth, language.Bounds.Width, 1);
    });

    [Fact]
    public Task SettingsRowsAlignAndCommonControlsHaveTooltips() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "Reading");
        await Render();

        var section = scope.Get<Control>("SettingsReadingSection");
        var titleX = DescendantText(section, "阅读器默认选项").TranslatePoint(default, scope.Window)!.Value.X;
        Assert.Equal(titleX, DescendantText(section, "默认打开格式").TranslatePoint(default, scope.Window)!.Value.X, 1);
        Assert.Equal(titleX, DescendantText(section, "启用 AI 阅读助手").TranslatePoint(default, scope.Window)!.Value.X, 1);

        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        await Render();
        var s3Section = scope.Get<Control>("SettingsSyncSection");
        var s3HelpX = scope.Get<TextBlock>("S3CustomSettingsHelpText").TranslatePoint(default, scope.Window)!.Value.X;
        Assert.Equal(s3HelpX, DescendantText(s3Section, "启用云端同步").TranslatePoint(default, scope.Window)!.Value.X, 1);
        Assert.Equal(s3HelpX, DescendantText(s3Section, "同步方式").TranslatePoint(default, scope.Window)!.Value.X, 1);

        foreach (var name in new[]
                 {
                     "S3SyncEnabledCheck", "S3PathStyleCheck", "S3SkipTlsVerifyCheck", "AutoBackupRetentionBox",
                     "DeleteBookAnnotationsCheck", "PluginBackgroundTasksCheck", "PluginDeveloperModeCheck",
                     "McpEnabledCheck", "McpTransportBox", "McpHttpPortBox", "BrowseCalibreButton",
                     "MainReaderEmbeddingModelDownloadButton"
                 })
        {
            Assert.True(HasTooltip(scope.Get<Control>(name)), name);
        }
    });

    [Fact]
    public Task ProxyTypingSavesOnlyAfterTypingStopsAndFlushesOnExit() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await scope.Call<Task<bool>>("FlushAppSettingsAsync");
        var proxy = scope.Get<TextBox>("NetworkProxyBox");
        var store = new AppSettingsStore(scope.Paths);
        proxy.Text = "http://127.0.0.1:7";
        await Task.Delay(1000);
        proxy.Text = "http://127.0.0.1:7890";
        await Task.Delay(1700);
        Assert.NotEqual(proxy.Text, (await store.LoadAsync()).Translation.GoogleProxyAddress);
        await Task.Delay(1100);
        Assert.Equal(proxy.Text, (await store.LoadAsync()).Translation.GoogleProxyAddress);

        proxy.Text = "http://127.0.0.1:7891";
        Assert.True(await scope.Call<Task<bool>>("FlushAppSettingsAsync"));
        Assert.Equal(proxy.Text, (await store.LoadAsync()).Translation.GoogleProxyAddress);
    });

    [Fact]
    public Task SettingsToolTipsWaitBeforeOpeningAndAutoDismiss() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("ShowSettingsSection", "General");
        await Render();

        var networkToggle = scope.Get<ToggleSwitch>("NetworkEnabledCheck");
        var proxyBox = scope.Get<TextBox>("NetworkProxyBox");
        Assert.Equal(1500, ToolTip.GetShowDelay(networkToggle));
        Assert.Equal(-1, ToolTip.GetBetweenShowDelay(networkToggle));
        Assert.Equal(1500, ToolTip.GetShowDelay(proxyBox));
        Assert.Equal(-1, ToolTip.GetBetweenShowDelay(proxyBox));

        scope.Set("_settingsToolTipDurationMs", 180);
        ToolTip.SetIsOpen(networkToggle, true);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        Assert.True(ToolTip.GetIsOpen(networkToggle));
        await Until(() => !ToolTip.GetIsOpen(networkToggle));
        Assert.False(ToolTip.GetIsOpen(networkToggle));
    });

    private static TextBlock DescendantText(Control root, string text) =>
        root.GetVisualDescendants().OfType<TextBlock>().First(block => block.Text == text);

    private static bool HasTooltip(Control control)
    {
        for (Control? current = control; current is not null; current = current.Parent as Control)
        {
            if (ToolTip.GetTip(current) is not null) return true;
        }
        return false;
    }

    [Theory]
    [InlineData(1024, 664, "zh-CN")]
    [InlineData(1294, 818, "zh-CN")]
    [InlineData(1920, 1080, "zh-CN")]
    [InlineData(1024, 664, "en-US")]
    public Task LayoutKeepsCategoriesAndS3ActionsWithinWindow(int width, int height, string language) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = width;
        scope.Window.Height = height;
        ((Libzora.App)Application.Current!).ApplyLanguage(language);
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        Assert.Null(scope.Window.FindControl<Control>("SystemChildren"));
        var categories = new[] { "General", "Library", "Reading", "Data", "Advanced", "Plugins", "About" };
        Assert.Equal(categories, scope.Get<StackPanel>("SettingsChildren").Children
            .OfType<Button>().Select(button => button.Tag?.ToString()));
        foreach (var category in categories)
        {
            scope.Call("ShowSettingsSection", category);
            await Render();
            var section = scope.Get<Control>($"Settings{category}Section");
            Assert.True(section.IsEffectivelyVisible);
            Assert.True(section.Bounds.Width <= 1120);
            foreach (var tab in scope.Get<StackPanel>("SettingsChildren").Children)
                AssertWithinWindow(tab, scope.Window);
            Capture(scope.Window, $"{language}-{width}-{category.ToLowerInvariant()}");
        }
        scope.Call("SystemS3SyncNavigationButton_Click", null, new RoutedEventArgs());
        await Render();
        var button = scope.Get<Button>("S3SaveSettingsButton");
        Assert.True(button.IsEffectivelyVisible);
        AssertWithinWindow(button, scope.Window);
        var initialPosition = button.TranslatePoint(default, scope.Window)!.Value;
        Capture(scope.Window, $"{language}-{width}-s3");
        scope.Get<Expander>("SettingsS3AdvancedExpander").IsExpanded = true;
        scope.Get<ScrollViewer>("SettingsScrollViewer").Offset = new Vector(0, 10000);
        await Render();
        AssertWithinWindow(button, scope.Window);
        Assert.Equal(initialPosition, button.TranslatePoint(default, scope.Window)!.Value);
        Capture(scope.Window, $"{language}-{width}-s3-bottom");
        ((Libzora.App)Application.Current!).ApplyLanguage("zh-CN");
    });

    private Task Run(Func<Task> action) => session.Session.Dispatch(async () => { await action(); return true; }, CancellationToken.None);

    private static async Task Render()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        await Task.Delay(150);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    /// <summary>
    /// Waits for a transition-driven property to reach its final value. Unlike
    /// <see cref="Until"/> this also pumps the headless render timer, because
    /// Avalonia transitions only advance when the render clock ticks: polling
    /// alone would spin until the deadline without the value ever moving.
    /// </summary>
    private static async Task UntilSettled(Func<bool> condition, string because)
    {
        var deadline = Task.Delay(TimeSpan.FromSeconds(8));
        while (!condition() && !deadline.IsCompleted)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }

        Assert.True(condition(), because);
    }

    private static void AssertWithinWindow(Control control, Window window)
    {
        var position = control.TranslatePoint(default, window)!.Value;
        Assert.True(position.X >= 0 && position.Y >= 0, control.Name);
        Assert.True(position.X + control.Bounds.Width <= window.Bounds.Width + 1, control.Name);
        Assert.True(position.Y + control.Bounds.Height <= window.Bounds.Height + 1, control.Name);
    }

    private static void Capture(Window window, string name)
    {
        var output = Environment.GetEnvironmentVariable("LIBZORA_SETTINGS_ARTIFACTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        using var image = window.CaptureRenderedFrame();
        image!.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static async Task<IDisposable> AcquireSettingsWriteLock(AppPaths paths)
    {
        var lease = await (Task<IDisposable>)typeof(AppSettingsStore).Assembly.GetType("Libzora.Infrastructure.SettingsWriteLock")!
            .GetMethod("AcquireAsync")!.Invoke(null, [paths, CancellationToken.None])!;
        return new TestLease(lease);
    }

    private sealed class TestLease(IDisposable lease) : IDisposable
    {
        private IDisposable? _lease = lease;
        public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
    }

    private sealed class TestWindow(MainWindow window, AppPaths paths, string directory) : IAsyncDisposable
    {
        private bool _closed;
        public MainWindow Window => window;
        public AppPaths Paths => paths;
        public ISyncService Sync => Field<ISyncService>("_s3SyncService");
        public T Get<T>(string name) where T : Control => window.FindControl<T>(name)!;
        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        public void Set(string name, object? value) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
        public object? Call(string name, params object?[] args)
        {
            var method = typeof(MainWindow).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(candidate => candidate.Name == name && !candidate.IsGenericMethodDefinition
                    && candidate.GetParameters().Length >= args.Length
                    && candidate.GetParameters().Skip(args.Length).All(parameter => parameter.IsOptional)
                    && candidate.GetParameters().Take(args.Length).Select((parameter, index) => args[index] is { } argument
                        ? parameter.ParameterType.IsInstanceOfType(argument)
                        : !parameter.ParameterType.IsValueType || Nullable.GetUnderlyingType(parameter.ParameterType) is not null)
                    .All(matches => matches));
            var invokeArgs = args.Length == method.GetParameters().Length
                ? args
                : [.. args, .. Enumerable.Repeat(Type.Missing, method.GetParameters().Length - args.Length)];
            return method.Invoke(window, invokeArgs);
        }
        public T Call<T>(string name, params object?[] args) => (T)Call(name, args)!;
        // A macOS window close hides the window. Persistence and exit tests
        // must request the same application quit as the tray and Cmd+Q.
        public void RequestQuit() => Call("RequestApplicationQuit");

        public static async Task<TestWindow> Create(AppSettings? settings = null, IBookFormatConverter? formatConverter = null,
            IReaderHostFactory? readerHostFactory = null, ISyncService? syncService = null,
            SyncProviderRegistry? syncProviders = null, S3SyncSettings? initialSyncSettings = null)
        {
            ((Libzora.App)Application.Current!).ApplyLanguage("zh-CN");
            var directory = Path.Combine(Path.GetTempPath(), "libzora-settings-tests", Guid.NewGuid().ToString("N"));
            var paths = new AppPaths(directory);
            paths.EnsureDirectories();
            // This fixture injects the installation-root library (the saved China region).
            await File.WriteAllTextAsync(Path.Combine(paths.Data, "account-session.json"), "{\"activeRegion\":0}");
            var initial = settings ?? new AppSettings
            {
                UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
                AutoUpdateCheckEnabled = false, AutoConnectDevice = false, GridGalleryDisplay = false
            };
            await new AppSettingsStore(paths).SaveAsync(initial);
            var library = new SqliteBookLibraryService(paths, new BookMetadataService());
            await library.InitializeAsync();
            if (initialSyncSettings is not null)
                await new S3SyncSettingsStore(paths, new TestSecretProtector()).SaveAsync(
                    Guid.NewGuid().ToString("N"), initialSyncSettings);
            var services = readerHostFactory is null && syncService is null && syncProviders is null ? null
                : new AppServices(new TestSecretProtector(),
                    FormatReaderHostFactory: readerHostFactory, SyncService: syncService, SyncProviders: syncProviders);
            var window = new MainWindow(paths, library, formatConverter: formatConverter,
                startupSettings: initial, services: services) { Width = 1294, Height = 818 };
            var scope = new TestWindow(window, paths, directory);
            window.Closed += (_, _) => scope._closed = true;
            scope.Set("_s3SyncStoredSettings", await scope.Sync.LoadSettingsAsync());
            // Keep UI tests independent of the plugins bundled with the app.
            scope.Set("_bundledPluginsDirectory", null);
            await scope.Field<ReaderDataService>("_readerData").InitializeAsync();
            scope.Call("PopulateSettingsControls");
            window.Show();
            await Render();
            // The desktop startup initializes these controls after the first
            // library page loads. Mirror that boundary so view/sort tests
            // exercise the same interactive state as the real window.
            scope.Call("SetupFilterControls");
            scope.Set("_filterControlsReady", true);
            scope.Set("_stage3Ready", true);
            scope.Set("_appSettingsStartupSettled", true);
            scope.Call("ConfigureAppSettingsAutoSave");
            return scope;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_closed)
            {
                await Call<Task<bool>>("FlushAppSettingsAsync");
                Set("_allowWindowCloseForS3Sync", true);
                window.Close();
            }
            await Task.Delay(30);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(directory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private sealed class TestSecretProtector : ISecretProtector
        {
            public byte[] Protect(byte[] value) => value.ToArray();
            public byte[] Unprotect(byte[] value) => value.ToArray();
        }
    }
}
