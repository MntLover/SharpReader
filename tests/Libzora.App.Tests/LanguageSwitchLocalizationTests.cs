using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task LanguageSwitchRefreshesClosedSelectorsAndTaskFlyout() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var app = (Libzora.App)Application.Current!;
        try
        {
            app.ApplyLanguage("zh-CN");
            await Render();
            var theme = scope.Get<ComboBox>("MainThemeBox");
            var font = scope.Get<ComboBox>("MainUiFontBox");
            Assert.Equal("黑白（默认）", theme.SelectionBoxItem);
            Assert.Equal("京华老宋体（默认）", font.SelectionBoxItem);
            // App.axaml styles a plain ComboBox selector; the derived selector
            // must still receive the settings-page sizing rule.
            Assert.Equal(38, theme.MinHeight);

            // Build the lazily created task flyout while Chinese is active so
            // its cached header has to refresh with the catalog too.
            scope.Call("EnsureBackgroundTaskFlyout");
            var flyout = scope.Field<Flyout>("_backgroundTaskFlyout");
            var panel = Assert.IsType<Border>(flyout.Content);
            var stack = Assert.IsType<StackPanel>(panel.Child);
            var headerBorder = Assert.IsType<Border>(stack.Children[0]);
            var header = Assert.IsType<Grid>(headerBorder.Child);
            var titleGroup = Assert.IsType<StackPanel>(header.Children[0]);
            var title = Assert.IsType<TextBlock>(titleGroup.Children[0]);
            Assert.Equal("任务记录", title.Text);

            app.ApplyLanguage("en-US");
            await Render();

            Assert.Equal("Black & white (default)", theme.SelectionBoxItem);
            Assert.Equal("KingHwa Old Song (default)", font.SelectionBoxItem);
            Assert.Equal("Task history", title.Text);
        }
        finally
        {
            app.ApplyLanguage("zh-CN");
        }
    });
}
