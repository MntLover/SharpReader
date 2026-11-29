using System.IO.Compression;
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

    [Theory]
    [InlineData("ReadingMaterialsSourceBox")]
    [InlineData("ReadingMaterialsTypeBox")]
    public Task ReadingMaterialExportEscapeKeepsSelectionWhileEitherFilterMenuIsOpen(string menu) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        scope.Get<Button>("ExportReadingMaterialsToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var box = scope.Get<ComboBox>(menu);
        box.IsDropDownOpen = true;
        Assert.False(scope.Call<bool>("TryExitReadingMaterialsExport", new KeyEventArgs { Key = Key.Escape }));
        Assert.True(scope.Field<bool>("_readingMaterialsExportMode"));
        Assert.All(scope.Window.ReadingMaterials, item => Assert.True(item.IsSelected));
        box.IsDropDownOpen = false;
        Assert.True(scope.Call<bool>("TryExitReadingMaterialsExport", new KeyEventArgs { Key = Key.Escape }));
        AssertExportModeClosed(scope);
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
        foreach (var name in new[] { "ReadingMaterialsSourceBox", "ReadingMaterialsTypeBox", "SelectAllReadingMaterialsButton",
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

    [Theory]
    [InlineData("poll")]
    [InlineData("manual-removal")]
    [InlineData("direct")]
    public Task ReadingMaterialHoverSurvivesRepeatedDisconnectedUpdates(string update) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (service, device) = await LoadDisconnectNotesAsync(scope, includeDeviceNotes: false);
        var item = Assert.Single(scope.Window.ReadingMaterials);
        item.IsSelected = true;
        scope.Call("UpdateReadingMaterialsActionState");
        var group = Assert.Single(scope.Window.ReadingMaterialGroups);
        group.IsExpanded = true;
        service.Devices = [];
        service.IsAttached = false;
        scope.Call("SetDisconnectedDeviceUi", (object?)null);
        Assert.Same(group, Assert.Single(scope.Window.ReadingMaterialGroups));
        // Let the one-time connection chrome change settle before hovering;
        // subsequent polls must not reset that stationary pointer.
        await Render();
        var card = ReadingMaterialCard(scope, item);
        scope.Window.MouseMove(card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), scope.Window)!.Value);
        await Render();
        Assert.True(card.IsPointerOver);
        var background = card.Background;
        var changes = 0;
        scope.Window.ReadingMaterialGroups.CollectionChanged += (_, _) => changes++;
        if (update == "manual-removal") scope.Set("_manuallyDisconnectedDeviceId", device.Identity);

        for (var pass = 0; pass < 3; pass++)
        {
            if (update == "direct") scope.Call("SetDisconnectedDeviceUi", (object?)null);
            else await scope.Call<Task>("RefreshDevicesAsync", false, CancellationToken.None);
            await Render();
            Assert.Same(group, Assert.Single(scope.Window.ReadingMaterialGroups));
            Assert.Same(card, ReadingMaterialCard(scope, item));
            Assert.True(card.IsPointerOver);
            Assert.Same(background, card.Background);
            Assert.True(group.IsExpanded);
            Assert.True(item.IsSelected);
        }
        Assert.Equal(0, changes);
        Assert.Empty(scope.Field<IReadOnlyList<KindleDevice>>("_devices"));
        Assert.Null(scope.Field<string?>("_manuallyDisconnectedDeviceId"));
        Capture(scope.Window, $"notes-disconnected-hover-{update}");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReadingMaterialDisconnectRemovesDeviceNotesOnlyOnce(bool exportMode) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (service, device) = await LoadDisconnectNotesAsync(scope, includeDeviceNotes: true);
        Assert.Equal(2, scope.Window.ReadingMaterials.Count);
        if (exportMode) scope.Call("SetReadingMaterialsExportMode", true);
        foreach (var item in scope.Window.ReadingMaterials) item.IsSelected = true;
        foreach (var group in scope.Window.ReadingMaterialGroups) group.IsExpanded = true;
        service.Devices = [];
        scope.Set("_manuallyDisconnectedDeviceId", device.Identity);
        scope.Call("SetDisconnectedDeviceUi", (object?)null);
        await Render();

        var local = Assert.Single(scope.Window.ReadingMaterials);
        Assert.Equal(ReadingMaterialSource.Local, local.Source);
        var remainingGroup = Assert.Single(scope.Window.ReadingMaterialGroups);
        Assert.All(remainingGroup.Items, item => Assert.Equal(ReadingMaterialSource.Local, item.Source));
        Assert.True(remainingGroup.IsExpanded);
        Assert.True(local.IsSelected);
        Assert.Equal("本地 1 条 · 设备 0 条 · 当前显示 1 条", scope.Get<TextBlock>("ReadingMaterialsSummaryText").Text);
        Assert.Equal(!exportMode, scope.Get<Button>("DeleteReadingMaterialsButton").IsEnabled);
        Assert.Equal(!exportMode, scope.Get<Button>("ReadingMaterialsLocateButton").IsEnabled);
        Assert.Equal(exportMode, scope.Get<Button>("ExportReadingMaterialsTextButton").IsEnabled);
        var card = ReadingMaterialCard(scope, local);
        scope.Window.MouseMove(card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), scope.Window)!.Value);
        await Render();
        Assert.True(card.IsPointerOver);
        var changes = 0;
        scope.Window.ReadingMaterialGroups.CollectionChanged += (_, _) => changes++;
        for (var pass = 0; pass < 3; pass++)
        {
            await scope.Call<Task>("RefreshDevicesAsync", false, CancellationToken.None);
            // The no-probe fallback also calls this same cleanup every poll.
            scope.Call("SetDisconnectedDeviceUi", (object?)null);
            await Render();
            Assert.Same(remainingGroup, Assert.Single(scope.Window.ReadingMaterialGroups));
            Assert.Same(card, ReadingMaterialCard(scope, local));
            Assert.True(card.IsPointerOver);
        }
        Assert.Equal(0, changes);
        Assert.Equal(3, service.AttachmentProbes);
        Assert.Equal(device.Identity, scope.Field<string?>("_manuallyDisconnectedDeviceId"));
    });

    private static Border ReadingMaterialCard(TestWindow scope, Stage3ReadingMaterialViewModel item) =>
        Assert.Single(scope.Get<Grid>("ReadingMaterialsPage").GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("readingMaterialCard") && ReferenceEquals(border.DataContext, item));

    private static async Task<(ReaderService Service, KindleDevice Device)> LoadDisconnectNotesAsync(
        TestWindow scope, bool includeDeviceNotes)
    {
        var pdfPath = PdfFixture.Write(scope.Paths.ReaderCache, outline: true);
        await scope.Field<SqliteBookLibraryService>("_library").ImportAsync([pdfPath]);
        await scope.Call<Task>("RefreshLibraryAsync");
        var book = Assert.Single(scope.Window.ViewModel.Books).Book;
        await scope.Field<ReaderDataService>("_readerData").SaveAnnotationAsync(new ReaderAnnotation
        {
            BookId = book.Id, BookFileId = book.Files[0].Id, ChapterPath = "pdf:page:1",
            SelectedText = "A complete local highlight remains stable while the disconnected Kindle is polled.",
            Color = "#FFE082", StartOffset = 0, EndOffset = 10
        }, CancellationToken.None);
        var device = Reader(scope, "DISCONNECT-HOVER", ReaderDeviceProfiles.Kindle);
        var service = new ReaderService
        {
            Devices = [device],
            Notes = includeDeviceNotes ? [new KindleClipping
            {
                Id = "disconnect:note", BookTitle = book.Title, Content = "A device highlight",
                Type = KindleClippingType.Highlight
            }] : []
        };
        await UseReaderServiceAsync(scope, service);
        await scope.Call<Task>("RefreshDevicesAsync", false, CancellationToken.None);
        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        scope.Get<ComboBox>("ReadingMaterialsSourceBox").SelectedIndex = 0;
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        // These tests drive polls explicitly rather than racing the live timer.
        scope.Field<Avalonia.Threading.DispatcherTimer>("_stage3Timer").Stop();
        return (service, device);
    }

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

    [Fact]
    public Task ReadingMaterialsShowsBookmarksSupportsAllFiveTypeFiltersAndLocatesBookmark() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var pdfPath = PdfFixture.Write(scope.Paths.ReaderCache, outline: true);
        await scope.Field<SqliteBookLibraryService>("_library").ImportAsync([pdfPath]);
        await scope.Call<Task>("RefreshLibraryAsync");
        var book = Assert.Single(scope.Window.ViewModel.Books).Book;
        var readerData = scope.Field<ReaderDataService>("_readerData");

        await readerData.SaveAnnotationAsync(new ReaderAnnotation
        {
            BookId = book.Id,
            BookFileId = book.Files[0].Id,
            ChapterPath = "pdf:page:1",
            SelectedText = "Highlight-only excerpt",
            Note = string.Empty,
            Color = "#FFE082",
            StartOffset = 0,
            EndOffset = 10
        }, CancellationToken.None);
        await readerData.SaveAnnotationAsync(new ReaderAnnotation
        {
            BookId = book.Id,
            BookFileId = book.Files[0].Id,
            ChapterPath = "pdf:page:1",
            SelectedText = "Annotated excerpt",
            Note = "Important note body",
            Color = "#81C784",
            StartOffset = 12,
            EndOffset = 22
        }, CancellationToken.None);
        var bookmark = new ReaderBookmark
        {
            BookId = book.Id,
            BookFileId = book.Files[0].Id,
            ChapterPath = "pdf:3",
            ChapterIndex = 2,
            Title = "Chapter Three",
            Quote = "残句尾声。\n\nBookmarked page line with clean paragraph text.",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await readerData.SaveBookmarkAsync(bookmark, CancellationToken.None);
        await readerData.SaveBookReflectionAsync(new ReaderBookReflection
        {
            BookId = book.Id,
            Content = "Deep reflection on this book"
        }, CancellationToken.None);

        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Render();

        Assert.False(scope.Get<TextBlock>("ReadingMaterialsStatusText").IsVisible);
        Assert.Equal(4, scope.Window.ReadingMaterials.Count);
        var bookmarkVm = Assert.Single(scope.Window.ReadingMaterials, item => item.LocalBookmark?.Id == bookmark.Id);
        Assert.Equal(ReadingMaterialKind.Bookmark, bookmarkVm.Kind);
        Assert.True(bookmarkVm.IsBookmark);
        Assert.Contains("Chapter Three", bookmarkVm.BookmarkMetaLabel);
        Assert.Equal("Bookmarked page line with clean paragraph text.", bookmarkVm.QuoteLabel);

        // Exercise all five type filter options via ReadingMaterialsTypeBox dropdown.
        var typeBox = scope.Get<ComboBox>("ReadingMaterialsTypeBox");
        Assert.Equal(5, typeBox.Items.Count);
        typeBox.SelectedIndex = 1; // Highlights
        await Render();
        Assert.Equal(ReadingMaterialKind.Highlight, Assert.Single(scope.Window.ReadingMaterials).Kind);

        typeBox.SelectedIndex = 2; // Notes
        await Render();
        Assert.Equal(ReadingMaterialKind.Note, Assert.Single(scope.Window.ReadingMaterials).Kind);

        typeBox.SelectedIndex = 3; // Bookmarks
        await Render();
        var filteredBookmark = Assert.Single(scope.Window.ReadingMaterials);
        Assert.Equal(bookmark.Id, filteredBookmark.LocalBookmark!.Id);
        scope.Window.ReadingMaterialGroups[0].IsExpanded = true;
        await Render();
        var bookmarkCard = Assert.Single(scope.Get<Grid>("ReadingMaterialsPage").GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("readingMaterialCard"));
        Assert.True(Assert.Single(bookmarkCard.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>(),
            path => path.Classes.Contains("readingBookmarkGlyph")).IsVisible);
        Assert.False(Assert.Single(bookmarkCard.GetVisualDescendants().OfType<Border>(),
            bar => bar.Classes.Contains("readingQuoteBar")).IsVisible);

        typeBox.SelectedIndex = 4; // Reflections
        await Render();
        Assert.Equal(ReadingMaterialKind.Reflection, Assert.Single(scope.Window.ReadingMaterials).Kind);

        typeBox.SelectedIndex = 0; // All
        await Render();
        Assert.Equal(4, scope.Window.ReadingMaterials.Count);

        // Selecting a bookmark enables Locate and navigates directly to the bookmarked PDF page.
        bookmarkVm.IsSelected = true;
        scope.Call("UpdateReadingMaterialsActionState");
        Assert.True(scope.Get<Button>("ReadingMaterialsLocateButton").IsEnabled);
        await scope.Call<Task>("OpenReadingMaterialAsync", bookmarkVm);
        await Render();
        Assert.True(scope.Get<Control>("ReaderRoot").IsVisible);
        Assert.Equal(3, scope.Field<NativePdfReaderHost>("_readerActiveHost").PageNumber);

        // Deleting the bookmark from ReadingMaterials removes it cleanly.
        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        bookmarkVm = Assert.Single(scope.Window.ReadingMaterials, item => item.LocalBookmark?.Id == bookmark.Id);
        await readerData.DeleteBookmarkAsync(bookmark.Id, CancellationToken.None);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.DoesNotContain(scope.Window.ReadingMaterials, item => item.LocalBookmark?.Id == bookmark.Id);
    });

    [Fact]
    public Task OpeningEpubOrPdfFromReadingMaterialsJumpsDirectlyWithoutLoadingSavedProgressFirst() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var epubPath = Path.Combine(scope.Paths.ReaderCache, "direct-jump.epub");
        var chapterTwoLead = string.Join(" ", Enumerable.Repeat("First page filler words in chapter two.", 70));
        var targetSentence = "DIRECT_JUMP_TARGET_SENTENCE";
        var chapterTwoBody = $"{chapterTwoLead} {targetSentence} " + string.Join(" ", Enumerable.Repeat("Trailing words in chapter two.", 30));
        using (var archive = ZipFile.Open(epubPath, ZipArchiveMode.Create))
        {
            WriteZipEntry("mimetype", "application/epub+zip");
            WriteZipEntry("META-INF/container.xml", "<container xmlns='urn:oasis:names:tc:opendocument:xmlns:container' version='1.0'><rootfiles><rootfile full-path='content.opf' media-type='application/oebps-package+xml'/></rootfiles></container>");
            WriteZipEntry("content.opf", "<package xmlns='http://www.idpf.org/2007/opf' version='2.0' unique-identifier='book'><metadata xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:identifier id='book'>direct-jump-epub</dc:identifier><dc:title>Direct Jump Epub</dc:title></metadata><manifest><item id='c1' href='ch1.xhtml' media-type='application/xhtml+xml'/><item id='c2' href='ch2.xhtml' media-type='application/xhtml+xml'/></manifest><spine><itemref idref='c1'/><itemref idref='c2'/></spine></package>");
            WriteZipEntry("ch1.xhtml", "<html xmlns='http://www.w3.org/1999/xhtml'><body><h1>Chapter One</h1><p>Last saved progress chapter.</p></body></html>");
            WriteZipEntry("ch2.xhtml", $"<html xmlns='http://www.w3.org/1999/xhtml'><body><h1>Chapter Two</h1><p>{chapterTwoBody}</p></body></html>");

            void WriteZipEntry(string name, string contents)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(contents);
            }
        }

        var pdfPath = PdfFixture.Write(scope.Paths.ReaderCache, outline: true);
        await scope.Field<SqliteBookLibraryService>("_library").ImportAsync([epubPath, pdfPath]);
        await scope.Call<Task>("RefreshLibraryAsync");
        var readerData = scope.Field<ReaderDataService>("_readerData");

        var epubBook = Assert.Single(scope.Window.ViewModel.Books, card => card.Title == "Direct Jump Epub").Book;
        var epubFile = Assert.Single(epubBook.Files);
        await readerData.SaveProgressAsync(new ReaderProgressRow(
            epubBook.Id, epubFile.Id, "ch1.xhtml", null, 0, 0, 5, 1, DateTimeOffset.UtcNow), CancellationToken.None);
        var epubTargetStart = $"Chapter Two {chapterTwoLead} ".Length;
        var epubAnnotation = new ReaderAnnotation
        {
            BookId = epubBook.Id,
            BookFileId = epubFile.Id,
            ChapterPath = "ch2.xhtml",
            SelectedText = targetSentence,
            Note = "Jump straight here",
            Color = "#FFE082",
            StartOffset = epubTargetStart,
            EndOffset = epubTargetStart + targetSentence.Length
        };
        await readerData.SaveAnnotationAsync(epubAnnotation, CancellationToken.None);

        var pdfBook = Assert.Single(scope.Window.ViewModel.Books, card => card.Book.Id != epubBook.Id).Book;
        var pdfFile = Assert.Single(pdfBook.Files);
        await readerData.SaveProgressAsync(new ReaderProgressRow(
            pdfBook.Id, pdfFile.Id, "pdf:page:1", null, 0, 0, 10, 0, DateTimeOffset.UtcNow), CancellationToken.None);
        var pdfBookmark = new ReaderBookmark
        {
            BookId = pdfBook.Id,
            BookFileId = pdfFile.Id,
            ChapterPath = "pdf:page:3",
            ChapterIndex = 2,
            Title = "Page 3",
            Quote = "Direct PDF page 3"
        };
        await readerData.SaveBookmarkAsync(pdfBookmark, CancellationToken.None);

        scope.Set("_readerIsPdf", false);
        await scope.Call<Task>("EnsureReaderHostsAsync");
        var epubNavigations = new List<Uri>();
        var epubHost = scope.Field<IReaderHost>("_readerActiveHost");
        epubHost.NavigationStarting += (_, args) => { if (args.Request is { } uri) epubNavigations.Add(uri); };

        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");

        var epubItem = Assert.Single(scope.Window.ReadingMaterials, item => item.LocalAnnotation?.Id == epubAnnotation.Id);
        await scope.Call<Task>("OpenReadingMaterialAsync", epubItem);
        await Render();
        Assert.Equal(1, scope.Field<int>("_readerChapterIndex"));
        Assert.Single(epubNavigations);
        Assert.EndsWith("ch2.xhtml", epubNavigations[0].LocalPath, StringComparison.OrdinalIgnoreCase);

        await scope.Call<Task>("CloseReaderCoreAsync", false);
        scope.Set("_readerIsPdf", true);
        await scope.Call<Task>("EnsureReaderHostsAsync");
        var pdfNavigations = new List<Uri>();
        var pdfHost = scope.Field<NativePdfReaderHost>("_readerActiveHost");
        pdfHost.NavigationStarting += (_, args) => { if (args.Request is { } uri) pdfNavigations.Add(uri); };

        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");

        var pdfItem = Assert.Single(scope.Window.ReadingMaterials, item => item.LocalBookmark?.Id == pdfBookmark.Id);
        await scope.Call<Task>("OpenReadingMaterialAsync", pdfItem);
        await Render();
        Assert.Equal(3, pdfHost.PageNumber);
        Assert.Single(pdfNavigations);
        Assert.Contains("#page=3", pdfNavigations[0].AbsoluteUri, StringComparison.OrdinalIgnoreCase);
    });
}
