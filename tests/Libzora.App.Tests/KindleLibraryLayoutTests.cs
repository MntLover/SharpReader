using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData(1024, "zh-CN")]
    [InlineData(1294, "zh-CN")]
    [InlineData(1024, "en-US")]
    public Task DeviceLibraryListShowsPresenceInSeparateColumnInsteadOfCover(int width, string language) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = width;
        ((Libzora.App)Application.Current!).ApplyLanguage(language);
        var cards = new[] { BookLibraryPresence.KindleOnly, BookLibraryPresence.Both, BookLibraryPresence.ComputerOnly }
            .Select((presence, index) => new KindleBookCardViewModel(new KindleBook
            {
                Title = new[] { "高性价比人生指南", "规模", "English Through Pictures, Book 1 and A Second Workbook of English (Updated Edition)" }[index],
                Authors = "Example author", Format = "azw3", RelativePath = $"documents/book-{index}.azw3",
                Size = 2_600_000, ModifiedAt = DateTimeOffset.UtcNow
            })).ToArray();
        foreach (var card in cards) scope.Window.DeviceBooks.Add(card);
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        scope.Get<TextBox>("DeviceBookSearchBox").Text = " ";
        scope.Get<Button>("DeviceViewToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        cards[0].SetLibraryPresence(BookLibraryPresence.KindleOnly);
        cards[1].SetLibraryPresence(BookLibraryPresence.Both);
        cards[2].SetLibraryPresence(BookLibraryPresence.ComputerOnly);
        await Render();

        var rows = scope.Get<ItemsControl>("DeviceBookListItems").GetVisualDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("deviceBookRow")).ToArray();
        Assert.Equal(3, rows.Length);
        var toolbar = scope.Get<Grid>("DeviceToolbar");
        var toolbarRight = toolbar.TranslatePoint(default, scope.Window)!.Value.X + toolbar.Bounds.Width;
        double? columnX = null;
        foreach (var border in rows)
        {
            Assert.Equal(new CornerRadius(0), border.CornerRadius);
            Assert.Equal(new Thickness(0), border.BorderThickness);
            var borderRight = border.TranslatePoint(default, scope.Window)!.Value.X + border.Bounds.Width;
            Assert.InRange(Math.Abs(borderRight - toolbarRight), 0, 1);
            var row = Assert.IsType<Grid>(border.Child);
            var card = Assert.IsType<KindleBookCardViewModel>(row.DataContext);
            Assert.Equal(3, row.ColumnDefinitions.Count);
            var icon = Assert.Single(row.GetVisualDescendants().OfType<ContentControl>(),
                control => control.Classes.Contains("deviceLibraryPresenceIcon"));
            var rightColumn = Assert.IsType<StackPanel>(icon.Parent);
            Assert.Equal(2, Grid.GetColumn(rightColumn));
            Assert.True(icon.IsVisible);
            Assert.Same(card, icon.Content);
            Assert.Equal(card.PresenceLabel, ToolTip.GetTip(icon));
            Assert.Equal(card.PresenceLabel, Avalonia.Automation.AutomationProperties.GetName(icon));
            Assert.Single(icon.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>(), path => path.IsVisible);
            AssertWithinWindow(icon, scope.Window);
            var point = icon.TranslatePoint(default, scope.Window)!.Value;
            Assert.True(point.X + icon.Bounds.Width <= toolbarRight + 1);
            if (columnX is { } previous) Assert.InRange(Math.Abs(point.X - previous), 0, 1);
            columnX = point.X;
            var cover = Assert.Single(row.Children.OfType<Border>(), child => Grid.GetColumn(child) == 0);
            Assert.Empty(cover.GetVisualDescendants().OfType<ContentControl>());
            Assert.True(point.X > cover.TranslatePoint(default, scope.Window)!.Value.X + cover.Bounds.Width);
            var texts = row.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToArray();
            Assert.DoesNotContain(texts, text => text.Contains("book-", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(texts, text => text.Contains("SHA-256", StringComparison.OrdinalIgnoreCase));
        }
        Capture(scope.Window, $"{language}-{width}-device-list-presence-column");
        cards[0].IsSelected = true;
        await Render();
        var selectedRow = Assert.Single(rows, row => ReferenceEquals(row.DataContext, cards[0]));
        Assert.Contains("selected", selectedRow.Classes);
        Assert.Equal(new CornerRadius(0), selectedRow.CornerRadius);
        Assert.Equal(AppAppearanceResources.GetBrush("SoftHoverBrush"), selectedRow.Background);

        scope.Get<ToggleSwitch>("ShowLibraryPresenceIconCheck").IsChecked = false;
        Assert.True(await scope.Call<Task<bool>>("FlushAppSettingsAsync"));
        await Render();
        Assert.All(cards, card => Assert.False(card.PresenceVisibility));
        var updatedIcons = scope.Get<ItemsControl>("DeviceBookListItems").GetVisualDescendants()
            .OfType<ContentControl>().Where(control => control.Classes.Contains("deviceLibraryPresenceIcon")).ToArray();
        Assert.Equal(3, updatedIcons.Length);
        Assert.All(updatedIcons, icon => Assert.False(icon.IsVisible));
    });

    [Fact]
    public Task DeviceScrollbarDragPreservesSelectionAndCardDragStillSelects() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        for (var i = 0; i < 40; i++)
            scope.Window.DeviceBooks.Add(new KindleBookCardViewModel(new KindleBook
            {
                Title = $"Book {i:00}", Format = "epub", RelativePath = $"book-{i:00}.epub"
            }));
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        scope.Get<TextBox>("DeviceBookSearchBox").Text = " ";
        await Render();
        var viewer = scope.Get<ScrollViewer>("DeviceBookGridScroll");
        Assert.True(viewer.Extent.Height > viewer.Viewport.Height);
        var bar = Assert.Single(viewer.GetVisualDescendants().OfType<ScrollBar>(),
            item => item.Orientation == Avalonia.Layout.Orientation.Vertical && item.IsVisible);
        var thumb = Assert.Single(bar.GetVisualDescendants().OfType<Thumb>());
        var selected = scope.Window.VisibleDeviceShelfBooks.Take(2).ToArray();
        foreach (var book in selected) book.IsSelected = true;
        scope.Call("UpdateDeviceBookSelectionUi");
        await Render();

        var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), scope.Window)!.Value;
        var end = new Point(start.X, start.Y + 80);
        scope.Window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await Render();
        Assert.False(scope.Field<bool>("_deviceRubberBandSelecting"));
        Assert.False(scope.Get<Control>("DeviceRubberBandRectangle").IsVisible);
        scope.Window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
        await Render();
        Assert.True(viewer.Offset.Y > 0);
        Assert.All(selected, book => Assert.True(book.IsSelected));
        Assert.Equal(2, scope.Window.DeviceBooks.Count(book => book.IsSelected));

        scope.Call("ClearDeviceBookSelection");
        viewer.Offset = default;
        await Render();
        var items = scope.Get<ItemsControl>("DeviceBookGridItems");
        var first = Assert.IsAssignableFrom<Control>(items.ContainerFromItem(scope.Window.VisibleDeviceShelfBooks[0]));
        var second = Assert.IsAssignableFrom<Control>(items.ContainerFromItem(scope.Window.VisibleDeviceShelfBooks[1]));
        var cardStart = first.TranslatePoint(new Point(20, 20), scope.Window)!.Value;
        var cardEnd = second.TranslatePoint(new Point(70, 100), scope.Window)!.Value;
        scope.Window.MouseDown(cardStart, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseMove(cardEnd, RawInputModifiers.LeftMouseButton);
        Assert.True(scope.Field<bool>("_deviceRubberBandSelecting"));
        scope.Window.MouseUp(cardEnd, MouseButton.Left, RawInputModifiers.None);
        await Render();
        Assert.True(scope.Window.DeviceBooks.Count(book => book.IsSelected) >= 2);

        scope.Call("SetDeviceBookView", false, false);
        await Render();
        var listViewer = scope.Get<ScrollViewer>("DeviceBookListScroll");
        var bottomRule = scope.Get<Border>("DeviceBookListBottomRule");
        Assert.True(listViewer.Extent.Height > listViewer.Viewport.Height);
        var rulePosition = bottomRule.TranslatePoint(default, scope.Window)!.Value;
        listViewer.Offset = new Vector(0, 100);
        await Render();
        Assert.True(listViewer.Offset.Y > 0);
        Assert.Equal(rulePosition, bottomRule.TranslatePoint(default, scope.Window)!.Value);
        Assert.Equal(listViewer.TranslatePoint(new Point(0, listViewer.Bounds.Height), scope.Window)!.Value.Y,
            rulePosition.Y + bottomRule.Bounds.Height, 1);
        Assert.All(scope.Get<ItemsControl>("DeviceBookListItems").GetVisualDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("bookRow")),
            row => Assert.Equal(new Thickness(0), row.BorderThickness));
        Capture(scope.Window, "device-list-fixed-bottom-rule-scrolled");
    });

    [Theory]
    [InlineData(1024, 664, "zh-CN")]
    [InlineData(1294, 804, "zh-CN")]
    [InlineData(1920, 1080, "zh-CN")]
    [InlineData(1024, 664, "en-US")]
    public Task KindleToolbarMatchesComputerLibrary(int width, int height, string language) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = width;
        scope.Window.Height = height;
        ((Libzora.App)Application.Current!).ApplyLanguage(language);
        foreach (var (title, index) in new[] { "Alpha · 阅读与思考", "Middle · A Reader's Notes", "Zulu · The Art of Reading" }.Select((title, index) => (title, index)))
            scope.Window.DeviceBooks.Add(new KindleBookCardViewModel(new KindleBook
            {
                Title = title, Authors = new[] { "Zulu", "Middle", "Alpha" }[index],
                Format = index == 2 ? "pdf" : "azw3", RelativePath = title + (index == 2 ? ".pdf" : ".azw3"),
                Size = 1_600_000, ModifiedAt = DateTimeOffset.UtcNow.AddDays(-index)
            }));
        scope.Get<TextBox>("DeviceBookSearchBox").Text = " ";
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        await Render();
        Assert.True(scope.Get<ScrollViewer>("DeviceBookGridScroll").IsVisible);
        Assert.False(scope.Get<ScrollViewer>("DeviceBookListScroll").IsVisible);
        Assert.Equal(3, scope.Window.VisibleDeviceBooks.Count);
        AssertKindleToolbar(scope);
        var gridToolbarBounds = GetToolbarControlBounds(scope.Get<StackPanel>("DeviceToolbarActions"), scope.Window);
        Capture(scope.Window, $"{language}-{width}-kindle-grid");

        var viewButton = scope.Get<Button>("DeviceViewToggleButton");
        viewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Null(viewButton.ContextMenu);
        Assert.True(scope.Get<ScrollViewer>("DeviceBookListScroll").IsVisible);
        await Render();
        Assert.Equal(3, scope.Window.VisibleDeviceBooks.Count);
        await Render();
        Assert.Equal(gridToolbarBounds, GetToolbarControlBounds(scope.Get<StackPanel>("DeviceToolbarActions"), scope.Window));

        // Sorting is always available, while opening filters leaves room for every control.
        scope.Get<ComboBox>("DeviceBookSortBox").SelectedIndex = 1;
        Assert.Equal("Zulu · The Art of Reading", scope.Window.VisibleDeviceBooks[0].Title);
        scope.Get<ComboBox>("DeviceBookSortBox").SelectedIndex = 2;
        scope.Get<Button>("DeviceBookFilterButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Render();
        AssertKindleToolbar(scope);
        AssertWithinWindow(scope.Get<ComboBox>("DeviceBookPresenceFilterBox"), scope.Window);
        Capture(scope.Window, $"{language}-{width}-kindle-list-filters");
        scope.Get<ComboBox>("DeviceBookFormatFilterBox").SelectedIndex = 2;
        Assert.Single(scope.Window.VisibleDeviceBooks);
        Assert.Equal("pdf", scope.Window.VisibleDeviceBooks[0].Book.Format);
        viewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(scope.Get<ScrollViewer>("DeviceBookGridScroll").IsVisible);
        Assert.Single(scope.Window.VisibleDeviceBooks);
        scope.Get<Button>("DeviceBookFilterButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Contains("active", scope.Get<Button>("DeviceBookFilterButton").Classes);
    });

    private static void AssertKindleToolbar(TestWindow scope)
    {
        var toolbar = scope.Get<Grid>("DeviceToolbar");
        var search = scope.Get<TextBox>("DeviceBookSearchBox");
        var actions = scope.Get<StackPanel>("DeviceToolbarActions");
        AssertWithinWindow(search, scope.Window);
        AssertWithinWindow(actions, scope.Window);
        foreach (var action in actions.GetVisualDescendants().OfType<Control>().Where(control => control is Button or ComboBox))
            AssertWithinWindow(action, scope.Window);
        var searchPosition = search.TranslatePoint(default, scope.Window)!.Value;
        var actionsPosition = actions.TranslatePoint(default, scope.Window)!.Value;
        Assert.True(search.Bounds.Width >= 239);
        Assert.True(actionsPosition.Y >= 38);
        Assert.True(searchPosition.X + search.Bounds.Width + 20 <= actionsPosition.X
                    || searchPosition.Y + search.Bounds.Height <= actionsPosition.Y,
            "Search and toolbar actions must not overlap.");
        var toolbarRight = toolbar.TranslatePoint(default, scope.Window)!.Value.X + toolbar.Bounds.Width;
        Assert.InRange(Math.Abs(toolbarRight - actionsPosition.X - actions.Bounds.Width), 0, 1);
    }

    [Fact]
    public Task DeviceLibraryViewAndSortRestoreFromSettings() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = false,
            DeviceLibraryViewMode = "List",
            DeviceBookSortMode = "author"
        });

        Assert.True(scope.Get<ScrollViewer>("DeviceBookListScroll").IsVisible);
        Assert.False(scope.Get<ScrollViewer>("DeviceBookGridScroll").IsVisible);
        Assert.Equal("author", (scope.Get<ComboBox>("DeviceBookSortBox").SelectedItem as ComboBoxItem)?.Tag);
    });

    [Fact]
    public Task DeviceLibraryViewAndSortPersist() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Get<Button>("DeviceViewToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scope.Get<ComboBox>("DeviceBookSortBox").SelectedIndex = 2;
        Assert.True(await scope.Call<Task<bool>>("FlushAppSettingsAsync"));

        var saved = await new AppSettingsStore(scope.Paths).LoadAsync();
        Assert.Equal("List", saved.DeviceLibraryViewMode);
        Assert.Equal("modified", saved.DeviceBookSortMode);
    });

    [Fact]
    public Task SwitchingFromDeviceLibraryToAllBooksPreservesCardsWithoutOpacityFlicker() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var pdfPath = Libzora.TestFixtures.PdfFixture.Write(scope.Paths.ReaderCache, outline: false);
        await scope.Field<SqliteBookLibraryService>("_library").ImportAsync([pdfPath]);
        await scope.Call<Task>("RefreshLibraryAsync");
        var initialCard = Assert.Single(scope.Window.ViewModel.ShelfBooks);

        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        await Render();
        Assert.False(scope.Get<Grid>("LibraryWorkspace").IsVisible);

        var shelfRebuilt = false;
        scope.Window.ViewModel.ShelfBooks.CollectionChanged += (_, _) => shelfRebuilt = true;
        scope.Get<Button>("AllBooksButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var workspace = scope.Get<Grid>("LibraryWorkspace");
        Assert.True(workspace.IsVisible);
        Assert.Equal(1d, workspace.Opacity);
        await Render();
        Assert.False(shelfRebuilt);
        Assert.Same(initialCard, Assert.Single(scope.Window.ViewModel.ShelfBooks));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BatchRemovingDeviceBooksUsesSingleOperationAndRefreshesVisibleShelf(bool partialFailure) => Run(async () =>
    {
        var books = Enumerable.Range(1, 3).Select(index => new KindleBook
        {
            Title = $"Distinct Title {index} Test",
            RelativePath = $"documents/book-{index}.azw3",
            Format = "azw3",
            Size = 1000
        }).ToArray();
        var kindle = new BatchRemoveKindleService { PartialFailure = partialFailure };
        kindle.Books.AddRange(books);
        var device = new KindleDevice
        {
            RootPath = "usb://kindle",
            VolumeSerial = "KINDLE-BATCH-REMOVE",
            Name = "Kindle Test",
            Transport = KindleTransport.Mtp
        };
        kindle.Devices = [device];
        await using var scope = await TestWindow.Create(new AppSettings
        {
            UiLanguage = "zh-CN",
            OnboardingCompleted = true,
            NetworkEnabled = false,
            AutoUpdateCheckEnabled = false,
            AutoConnectDevice = true,
            GridGalleryDisplay = false,
            StackBookSeries = false
        });
        await scope.Field<DeviceModelStore>("_deviceModelStore").InitializeAsync();
        scope.Set("_kindle", kindle);
        scope.Set("_acceptedDeviceId", device.Identity);
        scope.Set("_devices", new[] { device });
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        await scope.Call<Task>("RefreshDeviceBooksCoreAsync", CancellationToken.None);
        await Render();
        Assert.Equal(3, scope.Window.VisibleDeviceShelfBooks.Count);

        var targets = scope.Window.DeviceBooks.Take(2).ToArray();
        var remove = scope.Call<Task>("DeleteDeviceBooksCoreAsync", device, (IReadOnlyList<KindleBookCardViewModel>)targets);
        if (partialFailure)
        {
            await Until(() => scope.Get<Control>("MessageOverlay").IsVisible);
            scope.Get<Button>("MessageOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        await remove;
        await Render();

        Assert.Equal(1, kindle.BatchRemoveCalls);
        var remaining = partialFailure ? 2 : 1;
        Assert.Equal(remaining, scope.Window.DeviceBooks.Count);
        Assert.Equal(remaining, scope.Window.VisibleDeviceShelfBooks.Count);
        Assert.Equal(remaining.ToString(), scope.Get<TextBlock>("DeviceBookCountText").Text);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DeviceSeriesSelectionAndMenusDeleteOnlyTheirConfirmedScope(bool grid) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var kindle = new BatchRemoveKindleService();
        var device = Reader(scope, "DEVICE-SERIES-REMOVE", ReaderDeviceProfiles.Kindle);
        kindle.Devices = [device];
        kindle.Books.AddRange(Enumerable.Range(1, 3).Select(index => new KindleBook
        {
            Title = $"星海 第{index}卷", Authors = "甲", Format = "azw3",
            RelativePath = $"documents/sea-{index}.azw3"
        }));
        await scope.Field<DeviceModelStore>("_deviceModelStore").InitializeAsync();
        scope.Set("_kindle", kindle);
        scope.Set("_acceptedDeviceId", device.Identity);
        scope.Set("_devices", new[] { device });
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        scope.Call("SetDeviceBookView", grid, false);
        await scope.Call<Task>("RefreshDeviceBooksCoreAsync", CancellationToken.None);
        await Render();

        var stack = Assert.Single(scope.Window.VisibleDeviceShelfBooks);
        Assert.Equal(3, stack.SeriesMembers.Count);
        var items = scope.Get<ItemsControl>(grid ? "DeviceBookGridItems" : "DeviceBookListItems");
        var card = Assert.IsAssignableFrom<Control>(items.ContainerFromItem(stack));
        if (!grid)
        {
            var presence = Assert.Single(card.GetVisualDescendants().OfType<ContentControl>(),
                control => control.Classes.Contains("deviceLibraryPresenceIcon"));
            Assert.Equal(2, Grid.GetColumn(Assert.IsType<StackPanel>(presence.Parent)));
            Assert.Equal(stack.PresenceLabel, ToolTip.GetTip(presence));
            Assert.Equal(stack.PresenceOpacity, presence.Opacity);
        }
        var point = card.TranslatePoint(new Point(20, 20), scope.Window)!.Value;
        scope.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        scope.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        await Render();
        // Like the computer shelf, a plain click selects only the front volume.
        Assert.True(stack.IsSelected);
        Assert.All(stack.SeriesMembers.Where(member => !ReferenceEquals(member, stack)),
            member => Assert.False(member.IsSelected));
        Assert.False(scope.Get<Control>("DeviceBookSelectionBar").IsVisible);

        // Ctrl-click adds all volumes of a partially selected stack.
        scope.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.Control);
        scope.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.Control);
        await Render();
        Assert.All(stack.SeriesMembers, member => Assert.True(member.IsSelected));
        Assert.Equal("已选择 3 本书", scope.Get<TextBlock>("DeviceBookSelectionText").Text);
        Assert.True(scope.Get<Control>("DeviceBookSelectionBar").IsVisible);
        Capture(scope.Window, grid ? "device-series-grid-selected" : "device-series-list-selected");

        if (grid)
        {
            scope.Get<Button>("ClearDeviceBookSelectionButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var start = card.TranslatePoint(new Point(card.Bounds.Width + 16, card.Bounds.Height + 16), scope.Window)!.Value;
            scope.Window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
            scope.Window.MouseMove(point, RawInputModifiers.LeftMouseButton);
            scope.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            await Render();
            Assert.All(stack.SeriesMembers, member => Assert.True(member.IsSelected));
        }

        var confirm = scope.Get<Control>("ConfirmationOverlay");
        var confirmText = scope.Get<TextBlock>("ConfirmationMessageText");
        var cancel = scope.Get<Button>("ConfirmationCancelButton");
        var ok = scope.Get<Button>("ConfirmationOkButton");
        scope.Get<Button>("DeleteSelectedDeviceBooksButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => confirm.IsVisible);
        Assert.Contains("3 本书", confirmText.Text);
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !confirm.IsVisible && !scope.Call<bool>("get_HasActiveDeviceOperations"));
        Assert.Equal(0, kindle.BatchRemoveCalls);

        // The front card is also a volume in the expanded strip. Its menu
        // there must capture that volume even while the whole stack is selected.
        scope.Call("ShowDeviceSeriesOverlay", stack);
        await Render();
        var volumeMenu = scope.Call<ContextMenu>("BuildDeviceBookContextMenu", stack, false);
        Assert.Contains(volumeMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "导出到电脑书库"));
        Assert.Single(volumeMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "从设备删除"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => confirm.IsVisible);
        Assert.Contains(stack.Title, confirmText.Text);
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Window.DeviceBooks.Count == 2 && !scope.Call<bool>("get_HasActiveDeviceOperations"));
        Assert.Equal(1, kindle.BatchRemoveCalls);
        Assert.DoesNotContain(stack.Book, kindle.Books);

        stack = Assert.Single(scope.Window.VisibleDeviceShelfBooks);
        var stackMenu = scope.Call<ContextMenu>("BuildDeviceBookContextMenu", stack, true);
        Assert.Contains(stackMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "导出到电脑书库（2）"));
        Assert.Single(stackMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "从设备删除所选（2）"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => confirm.IsVisible);
        Assert.Contains("2 本书", confirmText.Text);
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Window.DeviceBooks.Count == 0 && !scope.Call<bool>("get_HasActiveDeviceOperations"));
        Assert.Equal(2, kindle.BatchRemoveCalls);
        Assert.Empty(kindle.Books);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DeviceLibraryRightClickDoesNotSelectAndListHoverFollowsPointer(bool grid) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var kindle = new BatchRemoveKindleService();
        var device = Reader(scope, "DEVICE-CONTEXT-HOVER", ReaderDeviceProfiles.Kindle);
        kindle.Devices = [device];
        kindle.Books.AddRange(
        [
            new KindleBook { Title = "高性价比人生指南", Authors = "作者甲", Format = "azw3", RelativePath = "documents/book-1.azw3" },
            new KindleBook { Title = "规模", Authors = "作者乙", Format = "azw3", RelativePath = "documents/book-2.azw3" },
            new KindleBook { Title = "星海 第1卷", Authors = "作者丙", Format = "azw3", RelativePath = "documents/sea-1.azw3" },
            new KindleBook { Title = "星海 第2卷", Authors = "作者丙", Format = "azw3", RelativePath = "documents/sea-2.azw3" }
        ]);
        await scope.Field<DeviceModelStore>("_deviceModelStore").InitializeAsync();
        scope.Set("_kindle", kindle);
        scope.Set("_acceptedDeviceId", device.Identity);
        scope.Set("_devices", new[] { device });
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        scope.Call("SetDeviceBookView", grid, false);
        await scope.Call<Task>("RefreshDeviceBooksCoreAsync", CancellationToken.None);
        await Render();

        var singleBook = scope.Window.VisibleDeviceShelfBooks.Single(card => card.Title == "规模");
        var otherBook = scope.Window.VisibleDeviceShelfBooks.Single(card => card.Title == "高性价比人生指南");
        var seriesStack = scope.Window.VisibleDeviceShelfBooks.Single(card => card.IsSeriesStack);
        var items = scope.Get<ItemsControl>(grid ? "DeviceBookGridItems" : "DeviceBookListItems");
        var singleContainer = Assert.IsAssignableFrom<Control>(items.ContainerFromItem(singleBook));
        var singleTarget = grid
            ? (Control)singleContainer.GetVisualDescendants().OfType<Grid>().First(element => ReferenceEquals(element.DataContext, singleBook))
            : singleContainer.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("deviceBookRow"));
        var seriesContainer = Assert.IsAssignableFrom<Control>(items.ContainerFromItem(seriesStack));
        var seriesTarget = grid
            ? (Control)seriesContainer.GetVisualDescendants().OfType<Grid>().First(element => ReferenceEquals(element.DataContext, seriesStack))
            : seriesContainer.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("deviceBookRow"));

        // Right-clicking an unselected single book must not select it,
        // while keeping the visual active highlight for the duration of the menu.
        singleTarget.RaiseEvent(new ContextRequestedEventArgs());
        await Render();
        Assert.All(scope.Window.DeviceBooks, book => Assert.False(book.IsSelected));
        Assert.False(scope.Get<Control>("DeviceBookSelectionBar").IsVisible);
        Assert.Contains("contextOpen", singleTarget.Classes);
        if (grid)
        {
            var openOutline = Assert.Single(singleTarget.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("bookOutline"));
            Assert.Equal((Avalonia.Media.BoxShadows)Application.Current!.FindResource("CardHoverShadow")!, openOutline.BoxShadow);
        }
        else
        {
            Assert.Equal(AppAppearanceResources.GetBrush("SoftHoverBrush"), Assert.IsType<Border>(singleTarget).Background);
        }
        scope.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Render();
        Assert.DoesNotContain("contextOpen", singleTarget.Classes);
        if (grid)
        {
            var closedOutline = Assert.Single(singleTarget.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("bookOutline"));
            Assert.Equal(default, closedOutline.BoxShadow);
        }
        else
        {
            Assert.Equal(Avalonia.Media.Brushes.Transparent, Assert.IsType<Border>(singleTarget).Background);
        }

        var singleMenu = scope.Call<ContextMenu>("BuildDeviceBookContextMenu", singleBook, true);
        var singleHeaders = singleMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString() ?? string.Empty).ToArray();
        Assert.Equal(["导出到电脑书库", "从设备删除"], singleHeaders);

        // Right-clicking an unselected series stack must not select its volumes either.
        seriesTarget.RaiseEvent(new ContextRequestedEventArgs());
        await Render();
        Assert.All(scope.Window.DeviceBooks, book => Assert.False(book.IsSelected));
        Assert.False(scope.Get<Control>("DeviceBookSelectionBar").IsVisible);
        scope.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Render();

        var seriesMenu = scope.Call<ContextMenu>("BuildDeviceBookContextMenu", seriesStack, true);
        var seriesHeaders = seriesMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString() ?? string.Empty).ToArray();
        Assert.Contains("导出到电脑书库（2）", seriesHeaders);
        Assert.Contains("从设备删除所选（2）", seriesHeaders);
        Assert.DoesNotContain("取消选择", seriesHeaders);

        // Explicit multi-selection is honored when right-clicking a selected item,
        // while right-clicking an unselected item targets only that item without selecting it.
        singleBook.IsSelected = true;
        otherBook.IsSelected = true;
        scope.Call("UpdateDeviceBookSelectionUi");
        var selectedMenu = scope.Call<ContextMenu>("BuildDeviceBookContextMenu", singleBook, true);
        var selectedHeaders = selectedMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString() ?? string.Empty).ToArray();
        Assert.Equal(["导出到电脑书库（2）", "从设备删除所选（2）", "取消选择"], selectedHeaders);

        seriesTarget.RaiseEvent(new ContextRequestedEventArgs());
        await Render();
        Assert.True(singleBook.IsSelected);
        Assert.True(otherBook.IsSelected);
        Assert.All(seriesStack.SeriesMembers, member => Assert.False(member.IsSelected));
        scope.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Render();
        var unselectedStackMenu = scope.Call<ContextMenu>("BuildDeviceBookContextMenu", seriesStack, true);
        var unselectedStackHeaders = unselectedStackMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString() ?? string.Empty).ToArray();
        Assert.Contains("导出到电脑书库（2）", unselectedStackHeaders);
        Assert.Contains("取消选择", unselectedStackHeaders);

        scope.Call("ClearDeviceBookSelection");
        await Render();

        if (grid)
        {
            var cardGrid = Assert.IsType<Grid>(singleTarget);
            var coverBorder = Assert.Single(cardGrid.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("bookCover"));
            Assert.Null(ToolTip.GetTip(coverBorder));
            var outline = Assert.Single(cardGrid.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("bookOutline"));
            var cardPoint = cardGrid.TranslatePoint(new Point(cardGrid.Bounds.Width / 2, cardGrid.Bounds.Height - 12), scope.Window)!.Value;
            scope.Window.MouseMove(cardPoint);
            await Until(() => cardGrid.Classes.Contains(":pointerover"));
            await Render();
            Assert.Equal((Avalonia.Media.BoxShadows)Application.Current!.FindResource("CardHoverShadow")!, outline.BoxShadow);
            scope.Window.MouseMove(new Point(10, 10));
            await Until(() => !cardGrid.Classes.Contains(":pointerover"));
            await Render();
            Assert.Equal(default, outline.BoxShadow);

            // Dragging from the left gutter (between sidebar and device shelf) starts rubber-band selection.
            var sidebar = scope.Get<Control>("LibrarySidebar");
            var sidebarRight = sidebar.TranslatePoint(new Point(sidebar.Bounds.Width, 0), scope.Window)!.Value.X;
            var gutterStart = new Point(sidebarRight + 10, cardGrid.TranslatePoint(new Point(0, 40), scope.Window)!.Value.Y);
            var gutterEnd = cardGrid.TranslatePoint(new Point(cardGrid.Bounds.Width * 0.7, cardGrid.Bounds.Height * 0.6), scope.Window)!.Value;
            scope.Window.MouseDown(gutterStart, MouseButton.Left, RawInputModifiers.None);
            scope.Window.MouseMove(gutterEnd, RawInputModifiers.LeftMouseButton);
            await Render();
            Assert.True(scope.Field<bool>("_deviceRubberBandSelecting"));
            Assert.True(scope.Get<Control>("DeviceRubberBandRectangle").IsVisible);
            scope.Window.MouseUp(gutterEnd, MouseButton.Left, RawInputModifiers.None);
            await Render();
            Assert.False(scope.Get<Control>("DeviceRubberBandRectangle").IsVisible);
            Assert.True(singleBook.IsSelected);
            scope.Call("ClearDeviceBookSelection");
        }
        else
        {
            var rows = scope.Get<ItemsControl>("DeviceBookListItems").GetVisualDescendants().OfType<Border>()
                .Where(border => border.Classes.Contains("deviceBookRow")).ToArray();
            Assert.Equal(3, rows.Length);
            foreach (var row in rows)
            {
                var hoverPoint = row.TranslatePoint(new Point(row.Bounds.Width * 0.55, row.Bounds.Height / 2), scope.Window)!.Value;
                scope.Window.MouseMove(hoverPoint);
                await Until(() => row.Classes.Contains(":pointerover"));
                await Render();
                Assert.Equal(Avalonia.Media.Brushes.Transparent, row.Background);
                var title = row.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text == ((KindleBookCardViewModel)row.DataContext!).DisplayTitle);
                Assert.Equal(Avalonia.Media.TextDecorations.Underline, title.TextDecorations);
                Assert.Equal(0.86, title.Opacity);
                foreach (var other in rows.Where(candidate => !ReferenceEquals(candidate, row)))
                {
                    Assert.DoesNotContain(":pointerover", other.Classes);
                    Assert.Equal(Avalonia.Media.Brushes.Transparent, other.Background);
                }
                Assert.All(scope.Window.DeviceBooks, book => Assert.False(book.IsSelected));
            }

            scope.Window.MouseMove(new Point(10, 10));
            await Until(() => rows.All(row => !row.Classes.Contains(":pointerover")));
            await Render();
            Assert.All(rows, row => Assert.Equal(Avalonia.Media.Brushes.Transparent, row.Background));

            // Rubber-band drag from the left gutter across device list rows selects every intersected item.
            var sidebar = scope.Get<Control>("LibrarySidebar");
            var sidebarRight = sidebar.TranslatePoint(new Point(sidebar.Bounds.Width, 0), scope.Window)!.Value.X;
            var dragStart = new Point(sidebarRight + 10, rows[0].TranslatePoint(new Point(0, 12), scope.Window)!.Value.Y);
            var dragEnd = rows[1].TranslatePoint(new Point(rows[1].Bounds.Width * 0.6, rows[1].Bounds.Height - 12), scope.Window)!.Value;
            scope.Window.MouseDown(dragStart, MouseButton.Left, RawInputModifiers.None);
            scope.Window.MouseMove(dragEnd, RawInputModifiers.LeftMouseButton);
            await Render();
            Assert.True(scope.Field<bool>("_deviceRubberBandSelecting"));
            Assert.True(scope.Get<Control>("DeviceRubberBandRectangle").IsVisible);
            scope.Window.MouseUp(dragEnd, MouseButton.Left, RawInputModifiers.None);
            await Render();
            Assert.False(scope.Get<Control>("DeviceRubberBandRectangle").IsVisible);
            Assert.True(scope.Window.DeviceBooks.Count(book => book.IsSelected) >= 2);
            Assert.True(scope.Get<Control>("DeviceBookSelectionBar").IsVisible);
        }
    });

    private sealed class BatchRemoveKindleService : IKindleDeviceService
    {
        public List<KindleDevice> Devices { get; set; } = [];
        public List<KindleBook> Books { get; } = [];
        public int BatchRemoveCalls { get; private set; }
        public bool PartialFailure { get; init; }
        public Task<IReadOnlyList<KindleDevice>> DetectDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KindleDevice>>(Devices);
        public Task<IReadOnlyList<KindleBook>> ScanBooksAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KindleBook>>(Books.ToArray());
        public Task<IReadOnlyList<KindleBook>> ScanBooksProgressivelyAsync(KindleDevice device, IProgress<KindleScanProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KindleBook>>(Books.ToArray());
        public Task SendBookAsync(KindleDevice device, BookFile bookFile, string sourcePath, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default, string? coverOverridePath = null) =>
            Task.CompletedTask;
        public Task RemoveBookAsync(KindleDevice device, KindleBook book, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task<KindleBookRemovalResult> RemoveBooksAsync(KindleDevice device, IReadOnlyList<KindleBook> books, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            BatchRemoveCalls++;
            if (PartialFailure)
            {
                Books.Remove(books[0]);
                throw new KindleBookRemovalException(new([books[0]], new Dictionary<KindleBook, string>
                {
                    [books[1]] = "Fixture batch canceled after one committed removal"
                }), new OperationCanceledException());
            }
            foreach (var removed in books)
                Books.RemoveAll(book => string.Equals(book.RelativePath, removed.RelativePath, StringComparison.OrdinalIgnoreCase));
            progress?.Report(new TransferProgress(books.Count, books.Count, "done"));
            return Task.FromResult(new KindleBookRemovalResult(books.ToArray(), new Dictionary<KindleBook, string>()));
        }
        public Task<string> ExportBookAsync(KindleDevice device, KindleBook book, string destinationDirectory, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Empty);
        public Task<IReadOnlyList<KindleDeviceResource>> ScanResourcesAsync(KindleDevice device, KindleResourceKind kind, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KindleDeviceResource>>([]);
        public Task SendResourceAsync(KindleDevice device, KindleResourceKind kind, string sourcePath, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task ExportResourceAsync(KindleDevice device, KindleDeviceResource resource, string destinationPath, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task RemoveResourceAsync(KindleDevice device, KindleDeviceResource resource, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task<IReadOnlyList<KindleClipping>> ReadClippingsAsync(KindleDevice device, CancellationToken cancellationToken = default, int maxItems = int.MaxValue) =>
            Task.FromResult<IReadOnlyList<KindleClipping>>([]);
        public Task DeleteClippingAsync(KindleDevice device, string clippingId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task DeleteClippingsAsync(KindleDevice device, IReadOnlyCollection<string> clippingIds, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task EjectAsync(KindleDevice device, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
