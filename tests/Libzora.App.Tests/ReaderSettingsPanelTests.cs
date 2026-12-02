using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

[Collection("Settings UI")]
[Trait("Category", "Slow")]
public sealed class ReaderSettingsPanelTests(SettingsUiSession session)
{
    [Fact]
    public Task CommonTypographyComesFirstAndAdvancedControlsRemainAvailable() => Run(async () =>
    {
        await using var scope = await ReaderTestWindow.Create();
        using var host = await ReaderAppearanceTests.LoadChapter(scope, new());
        Open(scope);
        await ReaderTests.Render();

        var header = scope.Get<Grid>("ReaderSettingsHeader");
        var close = scope.Get<Button>("ReaderLayoutCloseButton");
        Assert.Same(header, close.Parent);
        Assert.Equal(1, Grid.GetColumn(close));
        Assert.Equal(0, Grid.GetRow(header));
        Assert.Equal(2, Grid.GetRow(scope.Get<Border>("ReaderSettingsFooter")));
        var reset = scope.Get<Button>("ReaderLayoutResetButton");
        Assert.NotEmpty(reset.GetVisualDescendants().OfType<TextBlock>());

        var sections = scope.Get<StackPanel>("ReaderLayoutPanel").Children;
        Assert.Equal(new[] { "ReaderBookScopePanel", "ReaderTextLayoutPanel", "ReaderAppearancePanel",
            "ReaderReadingAidsPanel", "ReaderMangaSection", "ReaderAppearanceSaveStatus" }, sections.Select(control => control.Name));
        var common = scope.Get<StackPanel>("ReaderCommonTypographyPanel");
        var commonControls = new[] { "ReaderFontScaleSlider", "ReaderFontFamilyBox", "ReaderLineHeightSlider",
            "ReaderBodyPaddingSlider", "ReaderParagraphSpacingTightOption" };
        Assert.Equal(commonControls.Length, common.Children.Count);
        for (var index = 0; index < commonControls.Length; index++)
            Assert.True(IsInside(scope.Get<Control>(commonControls[index]), common.Children[index]));

        var expander = scope.Get<Expander>("ReaderAdvancedTypographyExpander");
        Assert.False(expander.IsExpanded);
        foreach (var name in new[] { "ReaderLatinFontFamilyBox", "ReaderAlignLeftOption", "ReaderMaxWidthSlider",
            "ReaderParagraphIndentCheck", "ReaderVerticalWritingCheck", "ReaderHyphenationCheck",
            "ReaderCjkLatinSpacingCheck", "ReaderAvoidWidowsCheck" })
        {
            var control = scope.Get<Control>(name);
            Assert.NotNull(control);
            Assert.True(IsInside(control, scope.Get<StackPanel>("ReaderAdvancedTypographyPanel")));
            // Avalonia may leave never-expanded content outside the visual
            // tree; IsEffectivelyVisible alone does not imply it is rendered.
            Assert.True(TopLevel.GetTopLevel(control) is null || !control.IsEffectivelyVisible);
        }
        Capture(scope, "reader-settings-common");
        Detach(scope);
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("pt-BR")]
    public Task CloseAndResetStayReachableWhileScrollingInSmallWindows(string language) => Run(async () =>
    {
        await using var scope = await ReaderTestWindow.Create();
        using var host = await ReaderAppearanceTests.LoadChapter(scope, new());
        var book = new Book { Id = Guid.NewGuid(), Title = "Settings preview" };
        using var bookCard = new BookCardViewModel(book, scope.Paths.Data);
        scope.Set("_readerBookCard", bookCard);
        scope.Set("_readerBookFile", new BookFile { Id = Guid.NewGuid(), BookId = book.Id, Format = "epub", RelativePath = "preview.epub" });
        ((App)Application.Current!).ApplyLanguage(language);
        scope.Window.MinWidth = 360;
        scope.Window.MinHeight = 420;
        scope.Window.Width = 480;
        scope.Window.Height = 620;
        Open(scope);
        await ReaderTests.Render();
        var card = scope.Get<Border>("ReaderLayoutSettingsCard");
        var close = scope.Get<Button>("ReaderLayoutCloseButton");
        var reset = scope.Get<Button>("ReaderLayoutResetButton");
        var scroll = scope.Get<ScrollViewer>("ReaderSettingsScroll");
        var initialClose = close.TranslatePoint(default, card)!.Value;
        Assert.True(initialClose.X > card.Bounds.Width / 2);
        AssertInsideCard(close, card);
        AssertInsideCard(reset, card);
        AssertInsideCard(scope.Get<StackPanel>("ReaderBookScopePanel"), card);
        foreach (var control in scope.Get<StackPanel>("ReaderCommonTypographyPanel").Children)
            Assert.True(control.Bounds.Width <= card.Bounds.Width - 50);

        scope.Get<Expander>("ReaderAdvancedTypographyExpander").IsExpanded = true;
        await Task.Delay(260);
        await ReaderTests.Render();
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        await ReaderTests.Render();
        Assert.True(scroll.Offset.Y > 0);
        Assert.Equal(initialClose, close.TranslatePoint(default, card)!.Value);
        AssertInsideCard(close, card);
        AssertInsideCard(reset, card);
        Capture(scope, "reader-settings-small-" + language);
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(scope.Get<Popup>("ReaderLayoutSettingsPopup").IsOpen);
        Detach(scope);
    });

    [Fact]
    public Task CollapsingKeepsAdvancedPreferencesThroughSaveReopenAndReset() => Run(async () =>
    {
        await using var scope = await ReaderTestWindow.Create();
        using var host = await ReaderAppearanceTests.LoadChapter(scope, new());
        Open(scope);
        await ReaderTests.Render();
        var expander = scope.Get<Expander>("ReaderAdvancedTypographyExpander");
        expander.IsExpanded = true;
        await Task.Delay(260);
        await ReaderTests.Render();
        scope.Get<Slider>("ReaderMaxWidthSlider").Value = 1440;
        scope.Get<RadioButton>("ReaderAlignLeftOption").IsChecked = true;
        scope.Get<ToggleSwitch>("ReaderAvoidWidowsCheck").IsChecked = true;
        scope.Get<ToggleSwitch>("ReaderHyphenationCheck").IsChecked = false;
        expander.IsExpanded = false;
        // A common change reads the entire form, including collapsed controls.
        scope.Get<Slider>("ReaderFontScaleSlider").Value = 1.6;
        scope.Get<Button>("ReaderLayoutCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(async () =>
        {
            var layout = (await new AppSettingsStore(scope.Paths).LoadAsync()).DefaultReaderLayout;
            return layout.FontScale == 1.6 && layout.MaxWidth == 1440 && layout.AlignLeft
                && layout.AvoidWidowsAndOrphans && !layout.HyphenateEnglish;
        });
        Open(scope);
        await ReaderTests.Render();
        Assert.False(expander.IsExpanded);
        Assert.Equal(1440, scope.Get<Slider>("ReaderMaxWidthSlider").Value);
        Assert.True(scope.Get<RadioButton>("ReaderAlignLeftOption").IsChecked);
        Assert.True(scope.Get<ToggleSwitch>("ReaderAvoidWidowsCheck").IsChecked);
        Assert.False(scope.Get<ToggleSwitch>("ReaderHyphenationCheck").IsChecked);
        scope.Get<Button>("ReaderLayoutResetButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(async () =>
        {
            var layout = (await new AppSettingsStore(scope.Paths).LoadAsync()).DefaultReaderLayout;
            return layout.FontScale == ReaderLayoutDefaults.DefaultFontScale
                && layout.MaxWidth == ReaderLayoutDefaults.DefaultMaxWidth
                && !layout.AlignLeft && !layout.AvoidWidowsAndOrphans && layout.HyphenateEnglish;
        });
        Assert.False(expander.IsExpanded);
        Assert.False(scope.Get<RadioButton>("ReaderAlignLeftOption").IsChecked);
        Detach(scope);
    });

    [Fact]
    public Task KeyboardExpansionAndCollapsingReturnFocusToTheHeader() => Run(async () =>
    {
        await using var scope = await ReaderTestWindow.Create();
        using var host = await ReaderAppearanceTests.LoadChapter(scope, new());
        Open(scope);
        await ReaderTests.Render();
        var expander = scope.Get<Expander>("ReaderAdvancedTypographyExpander");
        var header = expander.GetVisualDescendants().OfType<ToggleButton>().Single(control => control.Name == "PART_HeaderSite");
        var popupRoot = TopLevel.GetTopLevel(expander)!;
        header.BringIntoView();
        Assert.True(header.Focus());
        popupRoot.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
        popupRoot.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
        Assert.True(expander.IsExpanded);
        await Task.Delay(260);
        await ReaderTests.Render();
        Capture(scope, "reader-settings-advanced");
        var control = scope.Get<ToggleSwitch>("ReaderAvoidWidowsCheck");
        control.BringIntoView();
        Assert.True(control.Focus());
        expander.IsExpanded = false;
        await ReaderTests.Render();
        Assert.Same(header, popupRoot.FocusManager!.GetFocusedElement());
        Assert.False(control.IsEffectivelyEnabled);
        await Task.Delay(260);
        await ReaderTests.Render();
        Assert.False(control.IsEffectivelyVisible);
        Detach(scope);
    });

    [Fact]
    public Task PdfAndMangaHideBothCommonAndAdvancedTypography() => Run(async () =>
    {
        await using var scope = await ReaderTestWindow.Create();
        using var host = await ReaderAppearanceTests.LoadChapter(scope, new());
        Open(scope);
        var common = scope.Get<StackPanel>("ReaderCommonTypographyPanel");
        var advanced = scope.Get<Expander>("ReaderAdvancedTypographyExpander");
        Assert.True(common.IsEffectivelyVisible);
        scope.Set("_readerMangaSettings", new MangaBookSettings { Enabled = true, Direction = MangaReadingDirection.VerticalScroll });
        scope.Call("SyncReaderMangaControls");
        Assert.False(common.IsEffectivelyVisible);
        Assert.False(advanced.IsEffectivelyVisible);
        Assert.True(scope.Get<StackPanel>("ReaderMangaOptionsPanel").IsEffectivelyVisible);
        Assert.False(scope.Get<StackPanel>("ReaderMangaSpreadPanel").IsEffectivelyVisible);
        scope.Set("_readerIsPdf", true);
        scope.Call("SyncReaderAppearanceControls");
        scope.Call("SyncReaderBookScopeControls");
        Assert.False(common.IsEffectivelyVisible);
        Assert.False(advanced.IsEffectivelyVisible);
        Assert.False(scope.Get<StackPanel>("ReaderMangaSection").IsVisible);
        Assert.False(scope.Get<StackPanel>("ReaderBookScopePanel").IsVisible);
        Assert.False(scope.Get<Border>("ReaderSettingsFooter").IsVisible);
        Assert.True(scope.Get<StackPanel>("ReaderAppearancePanel").IsEffectivelyVisible);
        Assert.True(scope.Get<StackPanel>("ReaderReadingAidsPanel").IsEffectivelyVisible);
        scope.Set("_readerIsPdf", false);
        scope.Set("_readerMangaSettings", new MangaBookSettings());
        scope.Call("SyncReaderAppearanceControls");
        Assert.True(common.IsEffectivelyVisible);
        Assert.True(advanced.IsEffectivelyVisible);
        Detach(scope);
    });

    private Task Run(Func<Task> action) => session.Session.Dispatch(async () => { await action(); return true; }, CancellationToken.None);
    private static void Open(ReaderTestWindow scope) => scope.Call("ReaderLayoutSettingsButton_Click", null, new RoutedEventArgs());
    private static void Detach(ReaderTestWindow scope)
    {
        scope.Get<Popup>("ReaderLayoutSettingsPopup").IsOpen = false;
        scope.Set("_readerActiveHost", null);
        scope.Get<ContentControl>("ReaderActiveHostSlot").Content = null;
    }
    private static bool IsInside(Control control, Control ancestor) => ReferenceEquals(control, ancestor)
        || control.GetVisualAncestors().Contains(ancestor) || control.GetLogicalAncestors().Contains(ancestor);
    private static void AssertInsideCard(Control control, Border card)
    {
        var position = control.TranslatePoint(default, card)!.Value;
        Assert.InRange(position.X, 0, card.Bounds.Width - control.Bounds.Width);
        Assert.InRange(position.Y, 0, card.Bounds.Height - control.Bounds.Height);
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
    }
    private static async Task Until(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(40);
        }
        Assert.True(await condition(), "Timed out waiting for settings to save.");
    }
    private static void Capture(ReaderTestWindow scope, string name)
    {
        var directory = Environment.GetEnvironmentVariable("LIBZORA_READER_ARTIFACTS");
        if (string.IsNullOrWhiteSpace(directory)) return;
        var visual = scope.Get<Popup>("ReaderLayoutSettingsPopup").Child!;
        Directory.CreateDirectory(directory);
        using var image = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)visual.Bounds.Width), Math.Max(1, (int)visual.Bounds.Height)));
        image.Render(visual);
        image.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
