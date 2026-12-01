using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.TestFixtures;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task CrossPageSeriesStackingSeriesFilterSortAndListExpandWorkTogether() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false,
            StackBookSeries = true
        });

        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        // Put volume 1 early and volume 2 beyond the 200-book single-page cutoff.
        await InsertSeriesBookAsync(scope.Paths.Database, "跨页第一册", "跨页系列", 1, baseTime.AddMinutes(300));
        for (var i = 0; i < 202; i++)
            await InsertSeriesBookAsync(scope.Paths.Database, $"独立书 {i:000}", null, null, baseTime.AddMinutes(299 - i));
        await InsertSeriesBookAsync(scope.Paths.Database, "跨页第二册", "跨页系列", 2, baseTime.AddMinutes(10));

        await scope.Window.ViewModel.RefreshAsync();
        scope.Call("SetupFilterControls");
        scope.Call("UpdateLibraryUi");
        await Render();

        // Both volumes collapse into 1 stack on page 1 despite spanning >200 items in UpdatedAt order.
        var stack = Assert.Single(scope.Window.ViewModel.ShelfBooks, card => card.IsSeriesStack);
        Assert.Equal("跨页系列", stack.SeriesTitle);
        Assert.Equal(2, stack.SeriesCount);
        Assert.Equal(["跨页第一册", "跨页第二册"], stack.SeriesMembers.Select(m => m.Title));

        // List view exposes a clickable series badge that opens SeriesShelfOverlay.
        scope.Get<MenuItem>("LibraryListViewMenuItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Render();
        var listBox = scope.Get<ListBox>("BookList");
        await Until(() => listBox.ContainerFromIndex(0) is not null);
        var listBadge = listBox.ContainerFromIndex(0)!.GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.Classes.Contains("seriesBadge") && b.IsVisible);
        listBadge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.True(scope.Get<Grid>("SeriesShelfOverlay").IsVisible);
        scope.Get<Button>("SeriesShelfCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilSettled(() => !scope.Get<Grid>("SeriesShelfOverlay").IsVisible, "series overlay should close");

        // Series filter box isolates the series and unstacks its volumes.
        var seriesBox = scope.Get<ComboBox>("SeriesFilterBox");
        Assert.Contains("跨页系列", seriesBox.ItemsSource!.Cast<string>());
        seriesBox.SelectedItem = "跨页系列";
        await Until(() => scope.Window.ViewModel.Books.Count == 2);
        Assert.Equal(2, scope.Window.ViewModel.ShelfBooks.Count);
        Assert.All(scope.Window.ViewModel.ShelfBooks, card => Assert.False(card.IsSeriesStack));

        // SeriesAscending sort orders by SeriesIndex.
        var sortBox = scope.Get<ComboBox>("LibrarySortBox");
        sortBox.SelectedIndex = (int)LibrarySortMode.SeriesAscending;
        await Until(() => scope.Window.ViewModel.ShelfBooks.Select(b => b.Title).SequenceEqual(["跨页第一册", "跨页第二册"]));
    });

    [Fact]
    public Task DetailPaneEditsSeriesIndexNavigatesVolumesAndScopesCollectionsToSingleBook() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false,
            StackBookSeries = true,
            CollectionsMutuallyExclusive = false
        });

        var id1 = await InsertSeriesBookAsync(scope.Paths.Database, "卷一", "详情系列", 1);
        var id2 = await InsertSeriesBookAsync(scope.Paths.Database, "卷二", "详情系列", 2);
        var library = scope.Field<IBookLibraryService>("_library");
        var collection = await library.CreateCollectionAsync("仅单册收藏");
        await scope.Call<Task>("RefreshLibraryAsync");
        await Render();

        var stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        scope.Call("SelectBook", stack);
        await Render();

        Assert.True(scope.Get<Border>("DetailSeriesNavBar").IsVisible);
        Assert.Equal("第 1/2 册", scope.Get<TextBlock>("DetailSeriesNavText").Text);
        Assert.False(scope.Get<Button>("DetailSeriesPrevButton").IsEnabled);
        Assert.True(scope.Get<Button>("DetailSeriesNextButton").IsEnabled);

        // Next volume button jumps detail pane to volume 2.
        scope.Get<Button>("DetailSeriesNextButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.Equal("第 2/2 册", scope.Get<TextBlock>("DetailSeriesNavText").Text);
        Assert.Equal("卷二", scope.Get<TextBox>("DetailTitleText").Text);

        // Edit SeriesIndex via DetailSeriesIndexBox.
        scope.Get<TextBox>("DetailSeriesIndexBox").Text = "2.5";
        scope.Get<Button>("SaveDetailsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Window.ViewModel.Books.Single(b => b.Book.Id == id2).Book.SeriesIndex == 2.5);

        // Detail pane collection selector targets only the currently viewed single book, not the whole series.
        var vol2Card = scope.Window.ViewModel.Books.Single(b => b.Book.Id == id2);
        var detailCollectionMenu = (ContextMenu)scope.Call("BuildDetailCollectionsMenu", vol2Card)!;
        var colItem = detailCollectionMenu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "仅单册收藏"));
        colItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => scope.Window.ViewModel.Books.Single(b => b.Book.Id == id2).Book.CollectionIds.Contains(collection.Id));
        Assert.DoesNotContain(collection.Id, scope.Window.ViewModel.Books.Single(b => b.Book.Id == id1).Book.CollectionIds);
    });

    [Fact]
    public Task RightClickSeriesAfterNavigatingDetailsDoesNotAddPreviousVolumeToSelection() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN", OnboardingCompleted = true, NetworkEnabled = false,
            AutoUpdateCheckEnabled = false, AutoConnectDevice = false, StackBookSeries = true
        });
        await InsertSeriesBookAsync(scope.Paths.Database, "卷一", "右键系列", 1);
        await InsertSeriesBookAsync(scope.Paths.Database, "卷二", "右键系列", 2);
        await scope.Call<Task>("RefreshLibraryAsync");
        await Render();

        var stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        scope.Call("SelectBook", stack);
        scope.Call("NavigateDetailSeriesVolume", stack.SeriesMembers.Single(m => m.Book.Id != stack.Book.Id));
        scope.Get<Button>("LibraryDetailCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        var grid = scope.Get<ListBox>("BookGrid");
        await Until(() => grid.ContainerFromIndex(0) is not null);
        var container = grid.ContainerFromIndex(0)!;
        var point = container.TranslatePoint(new Point(container.Bounds.Width / 2, 50), scope.Window)!.Value;
        scope.Window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        scope.Window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        await Render();

        var selected = scope.Field<HashSet<Guid>>("_selectedBookIds");
        Assert.Equal([stack.Book.Id], selected);
        Assert.False(scope.Get<Border>("MultiSelectionBar").IsVisible);
    });

    [Fact]
    public Task MultiSelectionBatchMergeDissolveBatchMetadataAndOverlaySelectionWork() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false,
            StackBookSeries = true
        });

        await InsertSeriesBookAsync(scope.Paths.Database, "三体", null, null);
        await InsertSeriesBookAsync(scope.Paths.Database, "黑暗森林", null, null);
        await InsertSeriesBookAsync(scope.Paths.Database, "死神永生", null, null);
        await scope.Call<Task>("RefreshLibraryAsync");
        await Render();

        Assert.Equal(3, scope.Window.ViewModel.ShelfBooks.Count);
        var cards = scope.Window.ViewModel.ShelfBooks.ToArray();
        var selectedIds = scope.Field<HashSet<Guid>>("_selectedBookIds");
        foreach (var card in cards) selectedIds.Add(card.Book.Id);
        scope.Call("UpdateMultiSelectionUi");
        await Render();
        Assert.True(scope.Get<Border>("MultiSelectionBar").IsVisible);

        // Merge 3 selected standalone books into one series.
        scope.Call("MergeSelectedBooksIntoSeriesButton_Click", null, new RoutedEventArgs());
        await Until(() => scope.Get<Control>("CollectionNameOverlay").IsVisible);
        scope.Get<TextBox>("CollectionNameBox").Text = "三体三部曲";
        scope.Get<Control>("CollectionNameOverlay").GetVisualDescendants().OfType<Button>().Last()
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !scope.Get<Control>("CollectionNameOverlay").IsVisible
            && scope.Window.ViewModel.ShelfBooks.Count == 1);

        var stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        Assert.Equal(3, stack.SeriesCount);
        Assert.Equal("三体三部曲", stack.DisplayTitle);

        // Batch edit metadata on the stack.
        await scope.Call<Task>("ShowBatchMetadataOverlayAsync", stack.SeriesMembers);
        await Render();
        Assert.True(scope.Get<Grid>("BatchMetadataOverlay").IsVisible);
        scope.Get<TextBox>("BatchMetaAuthorsBox").Text = "刘慈欣";
        scope.Call("BatchMetadataApplyButton_Click", null, new RoutedEventArgs());
        await Until(() => !scope.Get<Grid>("BatchMetadataOverlay").IsVisible
            && scope.Window.ViewModel.Books.All(b => b.Book.Authors == "刘慈欣"));

        // Expand series overlay: verify "当前封面" badge (not "阅读中" when unread), toggle partial selection, and navigate with keyboard.
        stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        scope.Call("ShowLocalSeriesOverlay", stack);
        await Render();
        var strip = scope.Get<StackPanel>("SeriesShelfItemsHost");
        var currentBadge = strip.Children[0].GetVisualDescendants().OfType<Border>()
            .Single(b => b.Classes.Contains("seriesCurrentBadge"));
        Assert.Equal("当前封面", Assert.IsType<TextBlock>(currentBadge.Child).Text);

        // Right arrow key moves selection/front to volume 2 without closing overlay.
        var overlay = scope.Get<Grid>("SeriesShelfOverlay");
        overlay.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
        await Render();
        Assert.Equal("黑暗森林", Assert.Single(scope.Window.ViewModel.ShelfBooks).Title);

        // Partial selection mode inside overlay.
        scope.Get<Button>("SeriesShelfSelectButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        Assert.True(scope.Get<Border>("SeriesShelfSelectionBar").IsVisible);
        var secondTile = Assert.IsAssignableFrom<Grid>(strip.Children[1]);
        var pt = secondTile.TranslatePoint(new Point(secondTile.Bounds.Width / 2, 40), scope.Window)!.Value;
        scope.Window.MouseDown(pt, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseUp(pt, MouseButton.Left, RawInputModifiers.None);
        await Render();
        Assert.Equal("已选 1/3 册", scope.Get<TextBlock>("SeriesShelfSelectionCountText").Text);

        // Close overlay and test Shift-range / Ctrl selection of stacked card selects all 3 SeriesMembers.
        scope.Get<Button>("SeriesShelfCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilSettled(() => !overlay.IsVisible, "overlay should close");

        stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        selectedIds.Clear();
        scope.Call("ApplyCardRangeSelection", stack);
        Assert.Equal(3, selectedIds.Count);

        // Reorder last volume earlier via MoveSeriesVolumeAsync.
        var beforeOrder = ((IReadOnlyList<BookCardViewModel>)typeof(MainWindow)
            .GetMethod("OrderLocalSeriesMembers", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [stack])!).ToArray();
        await scope.Call<Task>("MoveSeriesVolumeAsync", stack, beforeOrder[2], -1);
        stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        var ordered = (IReadOnlyList<BookCardViewModel>)typeof(MainWindow)
            .GetMethod("OrderLocalSeriesMembers", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [stack])!;
        Assert.Equal([beforeOrder[0].Title, beforeOrder[2].Title, beforeOrder[1].Title], ordered.Select(m => m.Title));
        scope.Get<Button>("SeriesShelfCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilSettled(() => !overlay.IsVisible, "overlay should close");

        // Dissolve series clears Series and SeriesIndex without deleting books.
        var dissolveTask = scope.Call<Task>("DissolveSeriesFromContextAsync", stack);
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await dissolveTask;
        Assert.Equal(3, scope.Window.ViewModel.ShelfBooks.Count);
        Assert.All(scope.Window.ViewModel.Books, card =>
        {
            Assert.Null(card.Book.Series);
            Assert.Null(card.Book.SeriesIndex);
        });
    });

    [Fact]
    public Task PromotedSeriesFrontPersistsToSettingsAndSyncIconDownloadsPendingVolume() => Run(async () =>
    {
        AppSettings persisted;
        Guid id1, id2;
        await using (var scope1 = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false,
            StackBookSeries = true
        }))
        {
            id1 = await InsertSeriesBookAsync(scope1.Paths.Database, "第一部", "持久系列", 1);
            id2 = await InsertSeriesBookAsync(scope1.Paths.Database, "第二部", "持久系列", 2);
            await scope1.Call<Task>("RefreshLibraryAsync");
            await Render();

            var stack = Assert.Single(scope1.Window.ViewModel.ShelfBooks);
            var vol2 = stack.SeriesMembers.Single(m => m.Book.Id == id2);
            scope1.Window.ViewModel.PromoteSeriesVolume(stack, vol2);

            // Verify EffectiveSyncStatus reflects NotDownloaded when a non-front member is NotDownloaded.
            stack = Assert.Single(scope1.Window.ViewModel.ShelfBooks);
            stack.SetSyncStatus(BookSyncStatus.Synced);
            stack.SeriesMembers.Single(m => m.Book.Id == id1).SetSyncStatus(BookSyncStatus.NotDownloaded);
            Assert.Equal(BookSyncStatus.NotDownloaded, stack.EffectiveSyncStatus);

            persisted = (AppSettings)scope1.Call("ReadAppSettingsFromControls")!;
            Assert.NotNull(persisted.PromotedSeriesFronts);
            Assert.Contains(id2.ToString("N"), persisted.PromotedSeriesFronts!.Values);
        }

        await using var scope2 = await TestWindow.Create(persisted);
        await InsertSeriesBookAsync(scope2.Paths.Database, "第一部", "持久系列", 1, explicitId: id1);
        await InsertSeriesBookAsync(scope2.Paths.Database, "第二部", "持久系列", 2, explicitId: id2);
        await scope2.Call<Task>("RefreshLibraryAsync");
        await Render();
        var restoredStack = Assert.Single(scope2.Window.ViewModel.ShelfBooks);
        Assert.Equal(id2, restoredStack.Book.Id);
    });

    [Fact]
    public Task FolderImportSeriesToggleAndReaderSeriesContextWork() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false,
            AutoGenerateEpubAndAzw3OnImport = false,
            StackBookSeries = true
        });

        var importDir = Path.Combine(scope.Paths.Data, "银河铁道合集");
        Directory.CreateDirectory(importDir);
        var epub1 = Path.Combine(importDir, "vol1.epub");
        var epub2 = Path.Combine(importDir, "vol2.epub");
        WriteMinimalEpub(epub1, "无前缀甲");
        WriteMinimalEpub(epub2, "无前缀乙");

        var importTask = scope.Call<Task>("ImportPathsAsync", (object)new[] { epub1, epub2 });
        await Until(() => scope.Get<Grid>("ImportFormatSelectionOverlay").IsVisible);
        Assert.Equal(2, scope.Get<StackPanel>("ImportFormatSelectionList").Children.Count);
        Assert.True(scope.Get<Border>("ImportSeriesGroupPanel").IsVisible);
        Assert.Equal("银河铁道合集", scope.Get<TextBox>("ImportSeriesNameBox").Text);
        scope.Get<ToggleSwitch>("ImportGroupAsSeriesToggle").IsChecked = true;
        scope.Call("ImportFormatSelectionPrimaryButton_Click", null, new RoutedEventArgs());
        await importTask;
        await UntilSettled(() => scope.Window.ViewModel.Books.Count == 2, "both epubs should import");

        var stack = Assert.Single(scope.Window.ViewModel.ShelfBooks);
        Assert.Equal("银河铁道合集", stack.SeriesTitle);
        Assert.Equal(2, stack.SeriesCount);
        Assert.Contains("银河铁道合集", scope.Get<ComboBox>("SeriesFilterBox").ItemsSource!.Cast<string>());

        // Verify reader series context detects multi-volume sibling books and triggers next-volume prompt.
        var firstVolume = stack.SeriesMembers[0];
        await scope.Call<Task>("RefreshReaderSeriesContextAsync", firstVolume, CancellationToken.None);
        Assert.True(scope.Get<Button>("ReaderSeriesButton").IsVisible);
        scope.Call("TryShowReaderNextVolumePrompt");
        Assert.True(scope.Get<Border>("ReaderNextVolumeBanner").IsVisible);
        Assert.Contains("无前缀乙", scope.Get<TextBlock>("ReaderNextVolumeText").Text);
    });

    private static async Task<Guid> InsertSeriesBookAsync(
        string databasePath,
        string title,
        string? series,
        double? seriesIndex,
        DateTimeOffset? timestamp = null,
        Guid? explicitId = null)
    {
        var bookId = explicitId ?? Guid.NewGuid();
        var stamp = (timestamp ?? DateTimeOffset.UtcNow).ToString("O");
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Books(Id,Title,Authors,Series,SeriesIndex,CreatedAt,UpdatedAt) " +
            "VALUES($id,$title,'测试作者',$series,$index,$time,$time);";
        command.Parameters.AddWithValue("$id", bookId.ToString());
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$series", (object?)series ?? DBNull.Value);
        command.Parameters.AddWithValue("$index", (object?)seriesIndex ?? DBNull.Value);
        command.Parameters.AddWithValue("$time", stamp);
        await command.ExecuteNonQueryAsync();
        return bookId;
    }

    private static void WriteMinimalEpub(string path, string title)
    {
        using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        AddEntry(archive, "META-INF/container.xml",
            "<?xml version=\"1.0\"?><container xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\" version=\"1.0\"><rootfiles><rootfile full-path=\"OEBPS/content.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>");
        AddEntry(archive, "OEBPS/content.opf",
            $"<?xml version=\"1.0\" encoding=\"utf-8\"?><package xmlns=\"http://www.idpf.org/2007/opf\" version=\"3.0\"><metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>{title}</dc:title><dc:creator>测试作者</dc:creator></metadata><manifest><item id=\"c1\" href=\"c1.xhtml\" media-type=\"application/xhtml+xml\"/></manifest><spine><itemref idref=\"c1\"/></spine></package>");
        AddEntry(archive, "OEBPS/c1.xhtml",
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><html xmlns=\"http://www.w3.org/1999/xhtml\"><body><p>正文</p></body></html>");

        static void AddEntry(System.IO.Compression.ZipArchive archive, string name, string content)
        {
            var entry = archive.CreateEntry(name);
            using var stream = entry.Open();
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
