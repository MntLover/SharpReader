using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Libzora.Core;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task ComputerMarqueeCanStartInTheBlankTopLeftShelfMargin(bool listView, bool filtersVisible) => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false, StackBookSeries = false
        });
        await SeedLayoutLibrary(scope);
        scope.Window.Width = 1024;
        if (listView)
            scope.Get<MenuItem>("LibraryListViewMenuItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (filtersVisible)
            scope.Get<Button>("FilterButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();

        var shelf = scope.Get<ListBox>(listView ? "BookList" : "BookGrid");
        var body = scope.Get<Grid>("LibraryBody");
        var sidebar = scope.Get<Control>("LibrarySidebar");
        var sidebarRight = sidebar.TranslatePoint(new Point(sidebar.Bounds.Width, 0), scope.Window)!.Value.X;
        var shelfOrigin = shelf.TranslatePoint(default, scope.Window)!.Value;
        var bodyTop = body.TranslatePoint(default, scope.Window)!.Value.Y;
        Assert.True(shelfOrigin.Y > bodyTop, "The blank margin is above the shelf viewport, below the toolbar/filters.");
        var startY = (bodyTop + shelfOrigin.Y) / 2;
        var second = (Control)shelf.ContainerFromIndex(1)!;
        var end = second.TranslatePoint(new Point(second.Bounds.Width * 0.6, second.Bounds.Height * 0.6), scope.Window)!.Value;

        // Cover both the left gutter and the blank margin directly above the
        // first item; the old row-aligned gutter test missed these negative-Y starts.
        foreach (var startX in new[] { sidebarRight + 2, shelfOrigin.X + 2 })
        {
            var start = new Point(startX, startY);
            scope.Window.MouseDown(start, MouseButton.Left);
            Assert.True(scope.Field<bool>("_rubberBandGestureActive"));
            Assert.True(scope.Field<Point>("_rubberBandStart").Y < 0);
            scope.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Render();
            Assert.True(scope.Field<bool>("_rubberBandSelecting"));
            Assert.True(scope.Get<Border>("RubberBandRectangle").IsVisible);
            Assert.All(scope.Window.ViewModel.Books, book => Assert.True(book.IsSelected));
            scope.Window.MouseUp(end, MouseButton.Left);
            await Render();
            Assert.False(scope.Field<bool>("_rubberBandGestureActive"));
            Assert.False(scope.Get<Border>("RubberBandRectangle").IsVisible);
            Assert.False(scope.Get<Control>("LibraryDetailPane").IsVisible);
            scope.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            await Render();
            Assert.All(scope.Window.ViewModel.Books, book => Assert.False(book.IsSelected));
        }

        // Do not turn header/sidebar input into a shelf drag just because it
        // is above or to the left of the active viewport.
        var toolbar = scope.Get<Grid>("LibraryToolbar");
        var toolbarY = toolbar.TranslatePoint(new Point(0, toolbar.Bounds.Height / 2), scope.Window)!.Value.Y;
        foreach (var start in new[] { new Point(sidebarRight + 2, toolbarY), new Point(sidebarRight - 2, startY) })
        {
            scope.Window.MouseDown(start, MouseButton.Left);
            Assert.False(scope.Field<bool>("_rubberBandGestureActive"));
            scope.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Render();
            Assert.False(scope.Field<bool>("_rubberBandSelecting"));
            scope.Window.MouseUp(end, MouseButton.Left);
        }
    });
}
