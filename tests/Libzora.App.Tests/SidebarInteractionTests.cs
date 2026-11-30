using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Libzora.Core;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData(AppTheme.Classic)]
    [InlineData(AppTheme.Beige)]
    [InlineData(AppTheme.Green)]
    public Task SettingsSelectorsKeepTransparentBackgroundWhenHoveredAndOpened(AppTheme theme) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<ComboBox>("MainThemeBox").SelectedIndex = (int)theme;
        scope.Call("SettingsButton_Click", null, new RoutedEventArgs());
        await Render();

        var selector = scope.Get<ComboBox>("UiLanguageBox");
        var point = selector.TranslatePoint(new Point(selector.Bounds.Width / 2, selector.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseMove(point);
        await Render();
        Assert.True(selector.IsPointerOver);
        Assert.Equal(ResourceColor("InkBrush"), ColorOf(selector.BorderBrush));
        Assert.Equal(new Thickness(0, 0, 0, 1), selector.BorderThickness);

        foreach (var isOpen in new[] { false, true })
        {
            selector.IsDropDownOpen = isOpen;
            await Render();
            var backgrounds = selector.GetVisualDescendants().OfType<Border>()
                .Where(border => border.Name is "Background" or "HighlightBackground").ToArray();
            Assert.NotEmpty(backgrounds);
            Assert.All(backgrounds, border => Assert.Equal(Colors.Transparent, ColorOf(border.Background)));
        }
        selector.IsDropDownOpen = false;
        scope.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        await Render();
        selector.IsDropDownOpen = false;
        await Render();
        Assert.True(selector.IsFocused);
        scope.Window.MouseMove(new Point(500, 20));
        await Render();
        Assert.False(selector.IsPointerOver);
        Assert.Equal(ResourceColor("HairlineBrush"), ColorOf(selector.BorderBrush));
    });

    [Theory]
    [InlineData("BookManagementSectionButton")]
    [InlineData("SettingsNavigationButton")]
    [InlineData("AllBooksButton")]
    public Task BeigeSidebarKeepsOneBackgroundThroughoutClick(string name) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<ComboBox>("MainThemeBox").SelectedIndex = (int)AppTheme.Beige;
        await Render();
        var button = scope.Get<Button>(name);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseMove(point);
        await Render();
        var expected = ColorOf(button.Background);
        var border = button.GetVisualDescendants().OfType<Border>().First();
        Assert.Null(button.Transitions);
        Assert.Null(border.Transitions);

        scope.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        foreach (var delay in new[] { 0, 30, 140 })
        {
            if (delay > 0) await Task.Delay(delay);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Assert.Equal(expected, ColorOf(button.Background));
            Assert.Equal(expected, ColorOf(border.Background));
            Assert.Equal(Colors.Transparent, ColorOf(button.BorderBrush));
        }
        scope.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        await Render();
        Assert.Equal(expected, ColorOf(button.Background));
        Assert.Equal(expected, ColorOf(border.Background));
    });

    [Theory]
    [InlineData(AppTheme.Classic)]
    [InlineData(AppTheme.Beige)]
    [InlineData(AppTheme.Green)]
    public Task SidebarPointerExitImmediatelyRestoresThemeBackground(AppTheme theme) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<ComboBox>("MainThemeBox").SelectedIndex = (int)theme;
        await Render();
        foreach (var name in new[] { "ReadingSectionButton", "SettingsNavigationButton", "AllBooksButton" })
        {
            var button = scope.Get<Button>(name);
            var border = button.GetVisualDescendants().OfType<Border>().First();
            var resting = ColorOf(border.Background);
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), scope.Window)!.Value;
            scope.Window.MouseMove(point);
            await Render();
            scope.Window.MouseMove(new Point(500, 20));
            foreach (var delay in new[] { 0, 30, 140 })
            {
                if (delay > 0) await Task.Delay(delay);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Assert.Equal(resting, ColorOf(border.Background));
                Assert.Null(border.Transitions);
            }
        }
    });
}
