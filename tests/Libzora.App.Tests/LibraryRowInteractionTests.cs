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
    [Fact]
    public Task ComputerListSharesRowHoverAndSelectionFill() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false, StackBookSeries = false
        });
        await SeedLayoutLibrary(scope);
        scope.Get<MenuItem>("LibraryListViewMenuItem")
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var items = scope.Get<ListBox>("BookList");
        await Render();

        var rows = items.GetVisualDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("bookRow"))
            .OrderBy(row => row.TranslatePoint(default, scope.Window)!.Value.Y).ToArray();
        Assert.True(rows.Length >= 2);
        Assert.All(rows, row => Assert.Equal(new Thickness(0), row.BorderThickness));
        var bottomRule = scope.Get<Border>("BookListBottomRule");
        var viewport = (Control)items;
        Assert.True(bottomRule.IsVisible);
        Assert.False(bottomRule.IsHitTestVisible);
        Assert.Equal(1, bottomRule.Bounds.Height);
        Assert.Equal(AppAppearanceResources.GetBrush("StrongBorderBrush"), bottomRule.Background);
        var viewportBottom = viewport.TranslatePoint(new Point(0, viewport.Bounds.Height), scope.Window)!.Value.Y;
        var ruleBottom = bottomRule.TranslatePoint(new Point(0, bottomRule.Bounds.Height), scope.Window)!.Value.Y;
        Assert.Equal(viewportBottom, ruleBottom, 1);
        var selectedRow = rows[0];
        var hoveredRow = rows[1];
        Assert.Contains("flatRow", hoveredRow.Classes);
        var text = ((Grid)hoveredRow.Child!).Children.OfType<StackPanel>()
            .SelectMany(panel => panel.GetVisualDescendants().OfType<TextBlock>())
            .Where(block => block.IsVisible).ToArray();
        Assert.NotEmpty(text);
        var textBounds = text.Select(block => block.Bounds).ToArray();
        var foregrounds = text.Select(block => block.Foreground).ToArray();
        var rowBounds = hoveredRow.Bounds;
        Assert.All(text, block => Assert.Equal(1, block.Opacity));
        Assert.All(text, block => Assert.Null(block.TextDecorations));

        // Keep an existing selection while the pointer visits a different row.
        SetSelected(selectedRow, true);
        var hoverPoint = hoveredRow.TranslatePoint(new Point(hoveredRow.Bounds.Width * 0.55,
            hoveredRow.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseMove(hoverPoint);
        await Until(() => hoveredRow.Classes.Contains(":pointerover"));
        await Render();
        Assert.Equal(AppAppearanceResources.GetBrush("SoftHoverBrush"), hoveredRow.Background);
        Assert.Equal(AppAppearanceResources.GetBrush("SoftHoverBrush"), selectedRow.Background);
        Assert.True(IsSelected(selectedRow));
        Assert.False(IsSelected(hoveredRow));
        Assert.All(text, block => Assert.Null(block.TextDecorations));
        Assert.All(text, block => Assert.Equal(1, block.Opacity));
        Assert.Equal(foregrounds, text.Select(block => block.Foreground).ToArray());
        Assert.Equal(textBounds, text.Select(block => block.Bounds).ToArray());
        Assert.Equal(rowBounds, hoveredRow.Bounds);
        Assert.Equal(AppAppearanceResources.GetBrush("HairlineBrush"), hoveredRow.BorderBrush);
        Assert.All(rows, row => Assert.Equal(new Thickness(0), row.BorderThickness));
        Capture(scope.Window, "computer-row-fill-hover");

        scope.Window.MouseMove(new Point(10, 10));
        await Until(() => !hoveredRow.Classes.Contains(":pointerover"));
        await Render();
        Assert.All(text, block => Assert.Null(block.TextDecorations));
        Assert.All(text, block => Assert.Equal(1, block.Opacity));
        Assert.Equal(Brushes.Transparent, hoveredRow.Background);

        // Selected rows retain their fill even when hovered; leaving does not deselect.
        SetSelected(hoveredRow, true);
        scope.Window.MouseMove(hoverPoint);
        await Render();
        Assert.Equal(AppAppearanceResources.GetBrush("SoftHoverBrush"), hoveredRow.Background);
        scope.Window.MouseMove(new Point(10, 10));
        await Render();
        Assert.True(IsSelected(hoveredRow));
        Assert.Equal(AppAppearanceResources.GetBrush("SoftHoverBrush"), hoveredRow.Background);
        Assert.All(rows, row => Assert.Equal(new Thickness(0), row.BorderThickness));

        // The fixed rule belongs only to list view; gallery chrome is unchanged.
        scope.Get<MenuItem>("LibraryGridViewMenuItem")
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Render();
        Assert.False(bottomRule.IsVisible);

        static bool IsSelected(Border row) => row.DataContext switch
        {
            BookCardViewModel book => book.IsSelected,
            _ => throw new InvalidOperationException()
        };
        void SetSelected(Border row, bool selected)
        {
            var computerBook = (BookCardViewModel)row.DataContext!;
            var selectedIds = scope.Field<HashSet<Guid>>("_selectedBookIds");
            if (selected) selectedIds.Add(computerBook.Book.Id);
            else selectedIds.Remove(computerBook.Book.Id);
            scope.Call("UpdateMultiSelectionUi");
        }
    });
}
