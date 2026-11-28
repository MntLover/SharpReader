using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.TestFixtures;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData("ReadingMaterialsSearchBox")]
    [InlineData("CancelReadingMaterialsExportButton")]
    public Task ReadingMaterialExportEscapeHidesActionsWithFocusedControl(string focus) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var search = scope.Get<TextBox>("ReadingMaterialsSearchBox");
        search.Text = "第一条";
        Assert.True(scope.Get<Control>(focus).Focus());
        scope.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        scope.Window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await Render();

        AssertExportModeClosed(scope);
        Assert.Equal("第一条", search.Text);
        Assert.Single(scope.Window.ReadingMaterials);
        Assert.All(scope.Window.ReadingMaterials, item => Assert.False(item.IsSelected));
    });

    [Fact]
    public Task ReadingMaterialExportSelectAllUsesCurrentFilterAndRefreshPreservesSelection() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        var search = scope.Get<TextBox>("ReadingMaterialsSearchBox");
        search.Text = "第一条";
        await Until(() => scope.Window.ReadingMaterials.Count == 1);
        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(Assert.Single(scope.Window.ReadingMaterials).IsSelected);
        search.Text = null;
        await Until(() => scope.Window.ReadingMaterials.Count == 2);
        Assert.Equal(1, scope.Window.ReadingMaterials.Count(item => item.IsSelected));

        var selectAll = scope.Get<Button>("SelectAllReadingMaterialsButton");
        Assert.Equal("全选", selectAll.Content);
        selectAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.All(scope.Window.ReadingMaterials, item => Assert.True(item.IsSelected));
        Assert.Equal("取消全选", selectAll.Content);
        selectAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.All(scope.Window.ReadingMaterials, item => Assert.False(item.IsSelected));
        Assert.False(scope.Get<Button>("ExportReadingMaterialsMarkdownButton").IsEnabled);

        scope.Window.ReadingMaterialGroups[0].IsSelected = true;
        scope.Call("UpdateReadingMaterialsActionState");
        var selectedId = Assert.Single(scope.Window.ReadingMaterials, item => item.IsSelected).KindleClipping!.Id;
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Equal(selectedId, Assert.Single(scope.Window.ReadingMaterials, item => item.IsSelected).KindleClipping!.Id);
        Assert.True(scope.Get<Button>("ExportReadingMaterialsMarkdownButton").IsEnabled);
        Assert.True(scope.Get<Button>("ExportReadingMaterialsTextButton").IsEnabled);

        search.Text = "无匹配结果";
        await Until(() => scope.Window.ReadingMaterials.Count == 0);
        Assert.False(selectAll.IsEnabled);
        Assert.False(scope.Get<Button>("ExportReadingMaterialsTextButton").IsEnabled);
        Assert.True(scope.Get<Button>("CancelReadingMaterialsExportButton").IsEnabled);
        scope.Get<Button>("CancelReadingMaterialsExportButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        search.Text = null;
        await Until(() => scope.Window.ReadingMaterials.Count == 2);
        AssertExportModeClosed(scope);
        Assert.All(scope.Window.ReadingMaterials, item => Assert.False(item.IsSelected));
    });

    [Fact]
    public Task ReadingMaterialExportEscapeClosesMessageBeforeLeavingExport() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var message = scope.Call<Task>("ShowMessageAsync", "测试提示", "虚构提示内容", null, null, null);
        await Until(() => scope.Get<Control>("MessageOverlay").IsVisible);
        scope.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        scope.Window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await message;
        Assert.True(scope.Get<Border>("ReadingMaterialsExportPanel").IsVisible);
        scope.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        scope.Window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        AssertExportModeClosed(scope);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReadingMaterialExportNavigationClearsModeAndSelection(bool library) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (library) scope.Call("ShowLibraryPage");
        else scope.Call("ShowStage3Page", scope.Get<Grid>("SettingsPage"), null);
        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        AssertExportModeClosed(scope);
        Assert.All(scope.Window.ReadingMaterials, item => Assert.False(item.IsSelected));
    });

    [Theory]
    [InlineData("zh-CN", 1024)]
    [InlineData("en-US", 1024)]
    [InlineData("zh-CN", 1294)]
    [InlineData("en-US", 1294)]
    public Task ReadingMaterialExportToolbarFitsAndAligns(string language, int width) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        scope.Window.Width = width;
        scope.Get<ComboBox>("UiLanguageBox").SelectedIndex = language == "en-US" ? 1 : 0;
        scope.Call("ApplyReadingMaterialsFilter");
        await Render();
        AssertWithinWindow(scope.Get<Button>("RefreshReadingMaterialsButton"), scope.Window);
        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        var search = scope.Get<TextBox>("ReadingMaterialsSearchBox");
        var origin = search.TranslatePoint(default, scope.Window)!.Value;
        foreach (var name in new[] { "ReadingMaterialsSourceBox", "SelectAllReadingMaterialsButton",
                     "ExportReadingMaterialsMarkdownButton", "ExportReadingMaterialsTextButton", "CancelReadingMaterialsExportButton" })
        {
            var control = scope.Get<Control>(name);
            Assert.True(control.IsEffectivelyVisible, name);
            AssertWithinWindow(control, scope.Window);
            Assert.Equal(origin.Y, control.TranslatePoint(default, scope.Window)!.Value.Y, 1);
            Assert.Equal(search.Bounds.Height, control.Bounds.Height, 1);
        }
        Assert.True(search.Bounds.Width >= 120);
        Assert.Contains(scope.Get<Border>("ReadingMaterialsExportPanel").GetVisualAncestors(),
            ancestor => ReferenceEquals(ancestor, scope.Get<Grid>("ReadingMaterialsToolbar")));
        Capture(scope.Window, $"notes-export-{language}-{width}");
    });

    private static async Task LoadExportNotesAsync(TestWindow scope)
    {
        var reader = Reader(scope, "KOBO-EXPORT-UI", ReaderDeviceProfiles.Kobo);
        var service = new ReaderService
        {
            Devices = [reader],
            Notes = [
                new KindleClipping { Id = "export:one", BookTitle = "测试书籍一", Content = "第一条摘录", Type = KindleClippingType.Highlight },
                new KindleClipping { Id = "export:two", BookTitle = "测试书籍二", Content = "第二条摘录", Type = KindleClippingType.Highlight }
            ]
        };
        await UseReaderServiceAsync(scope, service);
        await scope.Call<Task>("RefreshDevicesAsync", false, CancellationToken.None);
        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
    }

    private static void AssertExportModeClosed(TestWindow scope)
    {
        Assert.False(scope.Field<bool>("_readingMaterialsExportMode"));
        Assert.False(scope.Get<Border>("ReadingMaterialsExportPanel").IsVisible);
        Assert.False(scope.Get<Button>("SelectAllReadingMaterialsButton").IsVisible);
        foreach (var name in new[] { "ExportReadingMaterialsMarkdownButton", "ExportReadingMaterialsTextButton", "CancelReadingMaterialsExportButton" })
            Assert.False(scope.Get<Button>(name).IsEffectivelyVisible);
        Assert.True(scope.Get<Button>("ExportReadingMaterialsToggleButton").IsEffectivelyVisible);
        Assert.True(scope.Get<Button>("RefreshReadingMaterialsButton").IsEffectivelyVisible);
        Assert.All(scope.Window.ReadingMaterialGroups, group => Assert.False(group.IsExportMode));
    }

    [Fact]
    public Task ReadingMaterialDefaultCardsHideCheckboxesAndSelectOnClick() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        scope.Window.ReadingMaterialGroups[0].IsExpanded = true;
        await Render();

        var page = scope.Get<Grid>("ReadingMaterialsPage");
        var card = Assert.Single(page.GetVisualDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("readingMaterialCard"))
            .Take(1));
        var checkBox = Assert.Single(card.GetVisualDescendants().OfType<CheckBox>());
        Assert.False(checkBox.IsVisible);
        Assert.DoesNotContain(card.GetVisualDescendants().OfType<Button>(), button => button is not CheckBox);
        Assert.False(scope.Get<Button>("DeleteReadingMaterialsButton").IsEnabled);

        var point = card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        await Render();

        Assert.Contains("selected", card.Classes);
        // The Kobo fixture is read-only: selecting it must not enable deletion.
        Assert.False(scope.Get<Button>("DeleteReadingMaterialsButton").IsEnabled);

        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.True(checkBox.IsVisible);
    });

    [Fact]
    public Task OpeningAnnotationFromReadingMaterialsNavigatesWithoutShowingNotesPanel() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var pdfPath = PdfFixture.Write(scope.Paths.ReaderCache, outline: true);
        await scope.Field<SqliteBookLibraryService>("_library").ImportAsync([pdfPath]);
        await scope.Call<Task>("RefreshLibraryAsync");
        var book = Assert.Single(scope.Window.ViewModel.Books).Book;
        var annotation = new ReaderAnnotation
        {
            BookId = book.Id,
            BookFileId = book.Files[0].Id,
            ChapterPath = "pdf:page:2",
            SelectedText = "Chapter Two excerpt",
            Note = "Remember this",
            Color = "#FFE082",
            StartOffset = 0,
            EndOffset = 7
        };
        await scope.Field<ReaderDataService>("_readerData").SaveAnnotationAsync(annotation, CancellationToken.None);

        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        var item = Assert.Single(scope.Window.ReadingMaterials, candidate => candidate.LocalAnnotation?.Id == annotation.Id);

        await scope.Call<Task>("OpenReadingMaterialAsync", item);
        await Render();

        Assert.True(scope.Get<Control>("ReaderRoot").IsVisible);
        Assert.Equal(2, scope.Field<NativePdfReaderHost>("_readerActiveHost").PageNumber);
        Assert.False(scope.Get<Control>("ReaderAssistantPanel").IsVisible);
        Assert.False(scope.Get<Control>("ReaderNotesView").IsVisible);
    });

    [Fact]
    public Task ReadingMaterialsAndWikipediaAlignRightEdgesAndJustifyCjkText() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var pdfPath = PdfFixture.Write(scope.Paths.ReaderCache, outline: true);
        await scope.Field<SqliteBookLibraryService>("_library").ImportAsync([pdfPath]);
        await scope.Call<Task>("RefreshLibraryAsync");
        var book = Assert.Single(scope.Window.ViewModel.Books).Book;
        var longChineseQuote = "无须成为一名科学家或以上任何一个领域的专家，你马上就可以发现，尽管它们代表了我们在生命中遇到的最复杂最多样化的过程，但每幅图都揭示了一些简单系统性规律性的东西。在每一幅图中，所有的数据都奇迹般地差不多排列成一条直线。";
        var annotation = new ReaderAnnotation
        {
            BookId = book.Id,
            BookFileId = book.Files[0].Id,
            ChapterPath = "pdf:page:1",
            SelectedText = longChineseQuote,
            Note = "动物、植物、城市与公司的活力增长和组织事实上都遵循类似的一般规律，这段讨论在全书中具有提纲挈领的意义，它说明从微小细胞到庞大都市都受同样的缩放律约束。",
            Color = "#FFE082",
            StartOffset = 0,
            EndOffset = 20
        };
        await scope.Field<ReaderDataService>("_readerData").SaveAnnotationAsync(annotation, CancellationToken.None);

        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        scope.Window.ReadingMaterialGroups[0].IsExpanded = true;
        await Render();

        var page = scope.Get<Grid>("ReadingMaterialsPage");
        var toolbar = scope.Get<Grid>("ReadingMaterialsToolbar");
        var card = Assert.Single(page.GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("readingMaterialCard"));
        var toolbarRight = toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), page)!.Value.X;
        var cardRight = card.TranslatePoint(new Point(card.Bounds.Width, 0), page)!.Value.X;
        Assert.InRange(Math.Abs(cardRight - toolbarRight), 0, 1.5);

        var justifiedBlocks = card.GetVisualDescendants().OfType<JustifiedTextBlock>()
            .Where(block => block.IsVisible)
            .ToArray();
        Assert.Equal(2, justifiedBlocks.Length);
        Assert.All(justifiedBlocks, block =>
        {
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Stretch, block.HorizontalAlignment);
            Assert.True(block.TextLayout!.TextLines.Count >= 2);
        });

        var wikiExtract = scope.Get<JustifiedTextBlock>("ReaderDictionaryWikipediaExtractText");
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Stretch, wikiExtract.HorizontalAlignment);
        wikiExtract.Text = longChineseQuote;
        var wikiContainer = Assert.IsType<Border>(wikiExtract.Parent!.Parent!.Parent);
        Assert.Equal(wikiContainer.Padding.Left, wikiContainer.Padding.Right);
    });
}
