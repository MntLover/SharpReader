using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Libzora.Core;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task ComputerListTextToolTipsFollowEllipsisAndResize() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await SeedLayoutLibrary(scope);
        var card = scope.Window.ViewModel.Books[0];
        card.Book.Title = "LMX2594\t 15-GHz Wideband PLLATINUM RF Synthesizer\r\nWith Phase Synchronization and JESD204B Support";
        card.Book.Authors = "Texas Instruments, Incorporated [SNAS696,C\n] — Semiconductor Product Documentation Department";
        card.Refresh(unloadCover: false);
        scope.Get<MenuItem>("LibraryListViewMenuItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Render();
        var row = scope.Get<ListBox>("BookList").GetVisualDescendants().OfType<Border>()
            .Single(border => border.Classes.Contains("bookRow") && ReferenceEquals(border.DataContext, card));
        var text = ((Grid)row.Child!).Children.OfType<StackPanel>()
            .Single(panel => Grid.GetColumn(panel) == 1).Children.OfType<TextBlock>().ToArray();
        Assert.Equal(2, text.Length);
        foreach (var block in text)
        {
            Assert.Equal(TextWrapping.NoWrap, block.TextWrapping);
            Assert.Equal(1, block.MaxLines);
            Assert.Equal(TextTrimming.CharacterEllipsis, block.TextTrimming);
            Assert.Single(block.TextLayout.TextLines);
            Assert.DoesNotContain('\n', block.Text!);
            Assert.DoesNotContain('\r', block.Text!);
            Assert.DoesNotContain('\t', block.Text!);
            Assert.True(block.TextLayout.TextLines[0].HasCollapsed);
            AssertFullTip(block, (string)block.Tag!);
        }

        // A value that fits the wide star column must become trimmed when its
        // actual arranged width shrinks, including after metadata is rebound.
        card.Book.Title = "A moderately long\r\nlibrary title";
        card.Book.Authors = "Texas Instruments, Incorporated [SNAS696,C\n]";
        card.Refresh(unloadCover: false);
        scope.Window.Width = 1920;
        await Render();
        foreach (var block in text)
        {
            Assert.False(block.TextLayout.TextLines[0].HasCollapsed);
            Assert.Null(ToolTip.GetTip(block));
            await Hover(block);
            Assert.False(ToolTip.GetIsOpen(block));
        }
        var wideWidth = text[0].Bounds.Width;
        scope.Window.Width = 1024;
        await Render();
        Assert.True(text[0].Bounds.Width < wideWidth);
        foreach (var block in text)
        {
            Assert.True(block.TextLayout.TextLines[0].HasCollapsed);
            AssertFullTip(block, (string)block.Tag!);
            await Hover(block);
            Assert.True(ToolTip.GetIsOpen(block));
            scope.Window.MouseMove(new Point(10, 10));
            card.IsTooltipEnabled = false;
            await Hover(block);
            Assert.False(ToolTip.GetIsOpen(block));
            card.IsTooltipEnabled = true;
            scope.Window.MouseMove(new Point(10, 10));
        }
        // Widening also dismisses an already-open tip immediately.
        await Hover(text[0]);
        Assert.True(ToolTip.GetIsOpen(text[0]));
        scope.Window.Width = 1920;
        await Render();
        foreach (var block in text)
        {
            Assert.Null(ToolTip.GetTip(block));
            Assert.False(ToolTip.GetIsOpen(block));
        }

        scope.Get<MenuItem>("LibraryGridViewMenuItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Render();
        var gridTitle = scope.Get<ListBox>("BookGrid").GetVisualDescendants().OfType<TextBlock>()
            .First(block => ReferenceEquals(block.DataContext, card) && block.Text == card.DisplayTitle);
        Assert.Equal(TextWrapping.Wrap, gridTitle.TextWrapping);
        Assert.Equal(2, gridTitle.MaxLines);

        async Task Hover(TextBlock block)
        {
            scope.Window.MouseMove(new Point(10, 10));
            ToolTip.SetShowDelay(block, 0);
            ToolTip.SetBetweenShowDelay(block, 0);
            var point = block.TranslatePoint(new Point(block.Bounds.Width / 2, block.Bounds.Height / 2), scope.Window)!.Value;
            scope.Window.MouseMove(point);
            await Render();
        }
    });

    [Fact]
    public Task ComputerListDescriptionToolTipContainsFullUntrimmedMetadata() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await SeedLayoutLibrary(scope);
        var card = scope.Window.ViewModel.Books[0];
        var description = string.Join("\n\n", Enumerable.Repeat(
            "This full description retains paragraphs and every character beyond the ninety-character shelf summary.", 4)) + " Full description ending.";
        card.Book.Description = description;
        card.Refresh(unloadCover: false);
        scope.Get<MenuItem>("LibraryListViewMenuItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Render();
        var block = scope.Get<ListBox>("BookList").GetVisualDescendants().OfType<TextBlock>()
            .Single(text => ReferenceEquals(text.DataContext, card) && text.Text == card.DescriptionSummaryLabel);
        Assert.EndsWith("…", block.Text);
        ToolTip.SetShowDelay(block, 0);
        var point = block.TranslatePoint(new Point(block.Bounds.Width / 2, block.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseMove(point);
        await Until(() => ToolTip.GetIsOpen(block));
        await Render();
        var tip = AssertFullTip(block, description);
        Assert.True(tip.TextLayout.TextLines.Count > 2);
        Assert.All(tip.TextLayout.TextLines, line => Assert.False(line.HasCollapsed));

        // The existing tip binding must follow later edits, not keep an old summary.
        card.Book.Description = "A revised full description.";
        card.Refresh(unloadCover: false);
        await Render();
        Assert.Equal(card.DescriptionLabel, tip.Text);
    });

    private static TextBlock AssertFullTip(TextBlock owner, string expected)
    {
        var tip = Assert.IsType<TextBlock>(ToolTip.GetTip(owner));
        Assert.Equal(expected, tip.Text);
        Assert.Equal(TextWrapping.Wrap, tip.TextWrapping);
        Assert.Equal(TextTrimming.None, tip.TextTrimming);
        Assert.Equal(0, tip.MaxLines);
        return tip;
    }
}
