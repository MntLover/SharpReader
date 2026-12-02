using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task BackgroundUiTextUsesTheActiveDesktopCatalog() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var app = (Libzora.App)Application.Current!;
        try
        {
            app.ApplyLanguage("ja-JP");
            Assert.Equal("ライブラリに戻る", await Task.Run(() => UiText.Get("返回书库")));

            app.ApplyLanguage("en-US");
            Assert.Equal("Back to library", await Task.Run(() => UiText.Get("返回书库")));
        }
        finally
        {
            app.ApplyLanguage("zh-CN");
        }
    });

    [Fact]
    public Task LanguageChangeRefreshesReadingMaterialsStatus() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var app = (Libzora.App)Application.Current!;
        const string source = "本地资料已读取；当前设备暂不支持读取笔记。";
        try
        {
            scope.Call("SetReadingMaterialsStatus", (Func<string>)(() => UiText.Get(source)), true);
            app.ApplyLanguage("ja-JP");
            Assert.Equal(
                "ローカル資料を読み込みました。このデバイスからのノートの読み取りはまだサポートされていません。",
                scope.Get<TextBlock>("ReadingMaterialsStatusText").Text);
        }
        finally
        {
            app.ApplyLanguage("zh-CN");
        }
    });

    [Fact]
    public Task SettingsCategoriesGroupGlobalOptionsAndIntegrations() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        await Render();
        Assert.True(scope.Get<Control>("SettingsGeneralSection").IsEffectivelyVisible);
        foreach (var (control, category) in new[]
        {
            ("UiLanguageBox", "General"), ("MainThemeBox", "General"),
            ("NetworkEnabledCheck", "General"), ("NetworkProxyPane", "General"),
            ("SettingsCalibreExpander", "Library"),
            ("SettingsMcpExpander", "Advanced"), ("SettingsDiagnosticsExpander", "Advanced"),
            ("ExportSoftwareLogsButton", "Advanced"), ("SettingsSendToKindleExpander", "Kindle")
        })
            Assert.Contains(scope.Get<Control>(control).GetVisualAncestors(),
                ancestor => ReferenceEquals(ancestor, scope.Get<Control>($"Settings{category}Section")));

        var data = scope.Get<StackPanel>("SettingsDataSection");
        Assert.Same(scope.Get<Border>("SettingsReadingDataSection"), data.Children.Last());
        scope.Call("OpenSettingsExpander", "Advanced", scope.Get<Expander>("SettingsDiagnosticsExpander"));
        await Render();
        Capture(scope.Window, "settings-diagnostics-single-title");
    });

    [Theory]
    [InlineData("zh-CN", "安全弹出设备", "Safely eject a device")]
    [InlineData("en-US", "Safely eject a device", "安全弹出设备")]
    public Task McpToolDescriptionsAreLocalizedSearchableTooltips(
        string language, string query, string switchedQuery) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var app = (Libzora.App)Application.Current!;
        var descriptions = new (string Control, string Resource)[]
        {
            ("McpBookLibraryEnabledCheck", "ListLibrary"),
            ("McpSearchBooksEnabledCheck", "SearchBooks"),
            ("McpBookMetadataEnabledCheck", "BookMetadata"),
            ("McpReadingProgressEnabledCheck", "ReadingProgress"),
            ("McpRecentBooksEnabledCheck", "RecentBooks"),
            ("McpTagsEnabledCheck", "Tags"),
            ("McpCollectionsEnabledCheck", "Collections"),
            ("McpBookFileEnabledCheck", "BookFile"),
            ("McpDeviceListEnabledCheck", "DeviceList"),
            ("McpDeviceStatusEnabledCheck", "DeviceStatus"),
            ("McpDeviceLibraryEnabledCheck", "DeviceLibrary"),
            ("McpEjectDeviceEnabledCheck", "EjectDevice"),
            ("McpSendToKindleEnabledCheck", "SendToKindle"),
            ("McpConvertBookEnabledCheck", "ConvertBook"),
            ("McpImportBookEnabledCheck", "ImportBook"),
            ("McpDeleteBookEnabledCheck", "DeleteBook"),
            ("McpDeleteDeviceBookEnabledCheck", "DeleteDeviceBook"),
            ("McpCollectionManageEnabledCheck", "CollectionManage"),
            ("McpBookContentEnabledCheck", "BookContent"),
            ("McpBookReflectionEnabledCheck", "BookReflection"),
            ("McpEditMetadataEnabledCheck", "EditMetadata"),
            ("McpTrashEnabledCheck", "Trash"),
            ("McpRestoreTrashEnabledCheck", "RestoreTrash")
        };
        try
        {
            app.ApplyLanguage(language);
            scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
            scope.Call("OpenSettingsExpander", "Advanced", scope.Get<Expander>("SettingsMcpExpander"));
            await Render();
            Capture(scope.Window, $"settings-mcp-tooltips-{language}");

            CheckDescriptions(language);
            await CheckSearch(query);
            var style = Assert.Single(scope.Get<Border>("McpSettingsSection").Styles.OfType<Style>());
            var setter = Assert.Single(style.Setters.OfType<Setter>(),
                candidate => candidate.Property == ContentControl.ContentTemplateProperty);
            var template = Assert.IsAssignableFrom<IDataTemplate>(setter.Value);
            var tooltipText = Assert.IsType<TextBlock>(template.Build("A long tooltip"));
            Assert.Equal(TextWrapping.Wrap, tooltipText.TextWrapping);
            Assert.Equal(420, tooltipText.MaxWidth);

            var toggle = scope.Get<ToggleSwitch>("McpEjectDeviceEnabledCheck");
            Assert.Equal(1500, ToolTip.GetShowDelay(toggle));
            scope.Set("_settingsToolTipDurationMs", 1000);
            ToolTip.SetIsOpen(toggle, true);
            Assert.True(ToolTip.GetIsOpen(toggle));
            await Render();
            var tooltipProperty = Assert.IsType<AttachedProperty<ToolTip?>>(
                typeof(ToolTip).GetField("ToolTipProperty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
            var tooltip = Assert.IsType<ToolTip>(toggle.GetValue(tooltipProperty));
            Assert.Same(template, tooltip.ContentTemplate);
            ToolTip.SetIsOpen(toggle, false);
            scope.Set("_settingsToolTipDurationMs", 180);
            ToolTip.SetIsOpen(toggle, true);
            Assert.True(ToolTip.GetIsOpen(toggle));
            await Until(() => !ToolTip.GetIsOpen(toggle));

            var switchedLanguage = language == "zh-CN" ? "en-US" : "zh-CN";
            app.ApplyLanguage(switchedLanguage);
            await Render();
            CheckDescriptions(switchedLanguage);
            await CheckSearch(switchedQuery);

            void CheckDescriptions(string activeLanguage)
            {
                var section = scope.Get<Border>("McpSettingsSection");
                var visibleText = section.GetLogicalDescendants().OfType<TextBlock>()
                    .Select(block => block.Text).ToArray();
                foreach (var (control, resource) in descriptions)
                {
                    var expected = Assert.IsType<string>(scope.Window.FindResource($"Ui.Mcp.Tool.{resource}Description"));
                    Assert.Equal(expected, ToolTip.GetTip(scope.Get<ToggleSwitch>(control)));
                    Assert.DoesNotContain(expected, visibleText);
                }
                var ejectTip = Assert.IsType<string>(ToolTip.GetTip(scope.Get<ToggleSwitch>("McpEjectDeviceEnabledCheck")));
                Assert.StartsWith(activeLanguage == "en-US" ? "Safely eject a device" : "安全弹出设备", ejectTip);
                Assert.Equal(scope.Window.FindResource("Ui.Mcp.AccessTokenHint"),
                    ToolTip.GetTip(scope.Get<TextBox>("McpAccessTokenBox")));
                Assert.Equal(scope.Window.FindResource("Ui.Mcp.TestConnectionHint"),
                    ToolTip.GetTip(scope.Get<Button>("McpTestConnectionButton")));
                var httpLabel = Assert.IsType<string>(scope.Window.FindResource("Ui.Mcp.Transport.Http"));
                var featuresHint = Assert.IsType<string>(scope.Window.FindResource("Ui.Mcp.FeaturesHint"));
                Assert.DoesNotContain("预留", httpLabel);
                Assert.DoesNotContain("reserved", httpLabel, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("下次启动", featuresHint);
                Assert.DoesNotContain("next time", featuresHint, StringComparison.OrdinalIgnoreCase);
            }

            async Task CheckSearch(string search)
            {
                var searchBox = scope.Get<TextBox>("SettingsSearchBox");
                searchBox.Text = search;
                await Until(() => scope.Get<ItemsControl>("SettingsSearchResults").Items
                    .OfType<Libzora.SettingsSearchResult>()
                    .Any(result => ReferenceEquals(result.Expander, scope.Get<Expander>("SettingsMcpExpander"))));
                searchBox.Text = string.Empty;
                await Render();
            }
        }
        finally
        {
            ToolTip.SetIsOpen(scope.Get<ToggleSwitch>("McpEjectDeviceEnabledCheck"), false);
            app.ApplyLanguage("zh-CN");
        }
    });

    [Fact]
    public Task McpRuntimeStatusMessagesUseActiveLanguage() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var app = (Libzora.App)Application.Current!;
        var messages = new (string Chinese, string English)[]
        {
            ("MCP 服务运行中", "MCP service is running"),
            ("MCP 服务已停止", "MCP service stopped"),
            ("MCP 服务启动中", "MCP service is starting"),
            ("MCP 服务启动失败", "MCP service failed to start"),
            ("MCP server 已安装", "MCP server is installed"),
            ("stdio 模式由客户端启动，请在客户端检查连接。", "In stdio mode, the client starts the server; check the connection in the client."),
            ("MCP 连接检查失败", "MCP connection check failed")
        };
        try
        {
            app.ApplyLanguage("en-US");
            foreach (var (chinese, english) in messages) Assert.Equal(english, UiText.Get(chinese));
            app.ApplyLanguage("zh-CN");
            foreach (var (chinese, _) in messages) Assert.Equal(chinese, UiText.Get(chinese));
        }
        finally { app.ApplyLanguage("zh-CN"); }
    });

    [Fact]
    public Task McpNewPermissionsRoundTripAndControlPromptTools() => Run(async () =>
    {
        Assert.False(new McpServerSettings().EditMetadataEnabled);
        Assert.False(new McpServerSettings().RestoreTrashEnabled);
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false,
            McpServer = new McpServerSettings
            {
                BookContentEnabled = false, BookReflectionEnabled = false,
                EditMetadataEnabled = true, TrashEnabled = false, RestoreTrashEnabled = true
            }
        });
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        scope.Call("OpenSettingsExpander", "Advanced", scope.Get<Expander>("SettingsMcpExpander"));
        await Render();

        var names = new[] { "McpBookContentEnabledCheck", "McpBookReflectionEnabledCheck",
            "McpEditMetadataEnabledCheck", "McpTrashEnabledCheck", "McpRestoreTrashEnabledCheck" };
        var initial = new[] { false, false, true, false, true };
        for (var index = 0; index < names.Length; index++)
        {
            var toggle = scope.Get<ToggleSwitch>(names[index]);
            Assert.Equal(initial[index], toggle.IsChecked);
            var previousVersion = scope.Field<long>("_mcpSettingsEditVersion");
            toggle.IsChecked = !initial[index];
            Assert.True(scope.Field<long>("_mcpSettingsEditVersion") > previousVersion, names[index]);
        }

        Assert.True(await scope.Call<Task<bool>>("FlushMcpSettingsAsync"));
        var saved = (await new AppSettingsStore(scope.Paths).LoadAsync()).McpServer;
        Assert.True(saved.BookContentEnabled);
        Assert.True(saved.BookReflectionEnabled);
        Assert.False(saved.EditMetadataEnabled);
        Assert.True(saved.TrashEnabled);
        Assert.False(saved.RestoreTrashEnabled);
        var features = scope.Call<IReadOnlyList<(string ToolName, string Description)>>("GetEnabledMcpFeatures", saved);
        foreach (var tool in new[] { "get_book_outline", "get_book_chapter_text", "get_pdf_outline",
                     "get_pdf_page_text", "get_book_reflection", "list_trash" })
            Assert.Contains(features, feature => feature.ToolName == tool);
        Assert.DoesNotContain(features, feature => feature.ToolName is "update_book_metadata" or "restore_trash_item");

        scope.Get<ToggleSwitch>("McpEditMetadataEnabledCheck").IsChecked = true;
        scope.Get<ToggleSwitch>("McpRestoreTrashEnabledCheck").IsChecked = true;
        var current = scope.Call<McpServerSettings>("ReadMcpSettingsFromControls");
        features = scope.Call<IReadOnlyList<(string ToolName, string Description)>>("GetEnabledMcpFeatures", current);
        Assert.Contains(features, feature => feature.ToolName == "update_book_metadata");
        Assert.Contains(features, feature => feature.ToolName == "restore_trash_item");

        var connection = scope.Get<Button>("McpTestConnectionButton");
        Assert.NotNull(ToolTip.GetTip(connection));
        connection.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Get<TextBlock>("McpSettingsStatusText").Text == "stdio 模式由客户端启动，请在客户端检查连接。");
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task NetworkSettingsTooltipsReflectActiveFeatures(string language) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        try
        {
            ((Libzora.App)Application.Current!).ApplyLanguage(language);
            scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
            await Render();

            var networkTip = Assert.IsType<string>(ToolTip.GetTip(scope.Get<ToggleSwitch>("NetworkEnabledCheck")));
            var proxyPaneTip = Assert.IsType<string>(ToolTip.GetTip(scope.Get<Grid>("NetworkProxyPane")));
            var proxyBoxTip = Assert.IsType<string>(ToolTip.GetTip(scope.Get<TextBox>("NetworkProxyBox")));

            Assert.Equal(proxyPaneTip, proxyBoxTip);
            Assert.DoesNotContain("在线匹配", networkTip, StringComparison.Ordinal);
            Assert.DoesNotContain("online matching", networkTip, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Google", proxyPaneTip, StringComparison.OrdinalIgnoreCase);
            Assert.Null(scope.Window.FindControl<TextBox>("TranslationGoogleProxyBox"));

            if (language == "zh-CN")
            {
                Assert.Contains("云同步", networkTip, StringComparison.Ordinal);
                Assert.Contains("在线 AI", networkTip, StringComparison.Ordinal);
                Assert.Contains("软件更新", networkTip, StringComparison.Ordinal);
                Assert.Contains("拼音模型", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("语音模型", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("Calibre", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("软件更新", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("系统代理", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("3 秒", proxyPaneTip, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains("Cloud sync", networkTip, StringComparison.Ordinal);
                Assert.Contains("online AI", networkTip, StringComparison.Ordinal);
                Assert.Contains("software updates", networkTip, StringComparison.Ordinal);
                Assert.Contains("pinyin models", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("TTS voice models", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("Calibre", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("software updates", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("system proxy", proxyPaneTip, StringComparison.Ordinal);
                Assert.Contains("3 seconds", proxyPaneTip, StringComparison.Ordinal);
            }
        }
        finally
        {
            ((Libzora.App)Application.Current!).ApplyLanguage("zh-CN");
        }
    });
}
