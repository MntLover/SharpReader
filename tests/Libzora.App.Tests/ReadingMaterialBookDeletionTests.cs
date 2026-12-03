using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReadingMaterialBookContextDeleteConfirmsRealCountsAndRefreshes(bool cancel) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (book, other) = await LoadBookDeletionNotes(scope);
        var library = scope.Field<IBookLibraryService>("_library");
        var beforeOther = await library.GetDeletionSummaryAsync(other);
        // Restrict visible records; the confirmation must still count hidden notes,
        // book reflections, bookmarks and progress directly from the database.
        scope.Get<TextBox>("ReadingMaterialsSearchBox").Text = "delete target";
        await Render();
        var group = Assert.Single(scope.Window.ReadingMaterialGroups);
        var row = ReadingMaterialBookRow(scope, group);
        var point = row.TranslatePoint(new Point(row.Bounds.Width - 15, row.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        scope.Window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        await Until(() => row.ContextMenu!.IsOpen);
        Assert.True(group.IsRowSelected);
        Assert.Contains("selected", ReadingMaterialBookGroup(row).Classes);
        var delete = Assert.Single(row.ContextMenu!.Items.OfType<MenuItem>());
        Assert.True(delete.IsEnabled);
        Assert.Equal("删除", delete.Header);
        delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        row.ContextMenu.Close();
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        var message = scope.Get<TextBlock>("ConfirmationMessageText").Text!;
        Assert.Contains("批注 1 条", message);
        Assert.Contains("笔记（含读后思考）2 条", message);
        Assert.Contains("书签 1 条", message);
        Assert.Contains("阅读进度 1 条", message);
        Assert.Contains("共 5 条", message);
        Assert.Contains("不可恢复", message);
        Assert.True(scope.Get<Control>("ConfirmationWarningIcon").IsVisible);
        Assert.Contains("destructive", scope.Get<Button>("ConfirmationOkButton").Classes);
        Assert.NotNull(await library.GetBookAsync(book));
        Capture(scope.Window, "notes-book-deletion-confirm");
        scope.Get<Button>(cancel ? "ConfirmationCancelButton" : "ConfirmationOkButton")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !scope.Field<bool>("_readingMaterialBookDeletionBusy"));
        Assert.Equal(beforeOther, await library.GetDeletionSummaryAsync(other));
        if (cancel)
        {
            Assert.NotNull(await library.GetBookAsync(book));
            Assert.Equal(new BookDeletionSummary(1, 2, 1, 1), await library.GetDeletionSummaryAsync(book));
            Assert.Empty(await library.GetTrashItemsAsync());
            Assert.Single(scope.Window.ReadingMaterialGroups);
        }
        else
        {
            Assert.Null(await library.GetBookAsync(book));
            Assert.Equal(new BookDeletionSummary(0, 0, 0, 0), await library.GetDeletionSummaryAsync(book));
            Assert.Equal(book, Assert.Single(await library.GetTrashItemsAsync()).BookId);
            Assert.Empty(scope.Window.ReadingMaterialGroups);
            scope.Get<TextBox>("ReadingMaterialsSearchBox").Text = null;
            await Render();
            Assert.Equal(other, Assert.Single(scope.Window.ReadingMaterialGroups).LocalBookId);
        }
        Assert.DoesNotContain("destructive", scope.Get<Button>("ConfirmationOkButton").Classes);
        Assert.False(scope.Get<Control>("ConfirmationWarningIcon").IsVisible);
    });

    [Fact]
    public Task ReadingMaterialBookHeaderDarkensOnlyBottomRuleOnHoverSelectionAndContext() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadBookDeletionNotes(scope);
        var group = scope.Window.ReadingMaterialGroups[0];
        var row = ReadingMaterialBookRow(scope, group);
        var toggle = Assert.Single(row.GetVisualDescendants().OfType<Button>(), button => button.Classes.Contains("readingMaterialBookToggle"));
        var parent = row.GetVisualParent()!;
        Assert.Equal(parent.Bounds.Width, row.Bounds.Width, 1);
        var point = row.TranslatePoint(new Point(10, row.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseMove(point, RawInputModifiers.None);
        await Render();
        Assert.Equal(Brushes.Transparent, row.Background);
        Assert.Equal(AppAppearanceResources.GetBrush("StrongBorderBrush"), ReadingMaterialBookGroup(row).BorderBrush);
        Assert.Equal(new Thickness(0, 0, 0, 1), ReadingMaterialBookGroup(row).BorderThickness);
        // Check the rendered template, not just Button.Background: Fluent has
        // its own presenter fill, which caused a second, darker partial rectangle.
        var toggleChrome = Assert.IsType<Border>(Assert.Single(toggle.GetVisualChildren()));
        Assert.Equal(Brushes.Transparent, toggleChrome.Background);
        Assert.Equal(Brushes.Transparent, ReadingMaterialBookGroup(row).Background);
        Capture(scope.Window, "notes-book-hover");
        scope.Window.MouseMove(new Point(10, 10), RawInputModifiers.None);
        await Render();
        Assert.Equal(AppAppearanceResources.GetBrush("HairlineBrush"), ReadingMaterialBookGroup(row).BorderBrush);
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scope.Window.MouseMove(new Point(10, 10), RawInputModifiers.None);
        await Render();
        Assert.Contains("selected", ReadingMaterialBookGroup(row).Classes);
        Assert.Equal(Brushes.Transparent, row.Background);
        Assert.Equal(AppAppearanceResources.GetBrush("StrongBorderBrush"), ReadingMaterialBookGroup(row).BorderBrush);
        Assert.Equal(new Thickness(0, 0, 0, 1), ReadingMaterialBookGroup(row).BorderThickness);
        Capture(scope.Window, "notes-book-selected");
        scope.Window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        scope.Window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        await Until(() => row.ContextMenu!.IsOpen);
        scope.Window.MouseMove(new Point(10, 10), RawInputModifiers.None);
        await Render();
        Assert.Equal(Brushes.Transparent, row.Background);
        Assert.Equal(AppAppearanceResources.GetBrush("StrongBorderBrush"), ReadingMaterialBookGroup(row).BorderBrush);
        Assert.Equal(new Thickness(0, 0, 0, 1), ReadingMaterialBookGroup(row).BorderThickness);
        Capture(scope.Window, "notes-book-context-menu");
        row.ContextMenu!.Close();
    });

    [Fact]
    public Task ReadingMaterialBookDeletionClearsAlreadyDeletedBookWithoutPurgingFiles() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (book, _) = await LoadBookDeletionNotes(scope);
        var library = scope.Field<IBookLibraryService>("_library");
        await library.DeleteAsync(book);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        var group = Assert.Single(scope.Window.ReadingMaterialGroups, candidate => candidate.LocalBookId == book);
        Assert.True(group.HasDeletedBook);
        var deletion = scope.Call<Task>("DeleteReadingMaterialBookAsync", group);
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await deletion;
        Assert.DoesNotContain(scope.Window.ReadingMaterialGroups, candidate => candidate.LocalBookId == book);
        Assert.Equal(book, Assert.Single(await library.GetTrashItemsAsync()).BookId);
    });

    [Fact]
    public Task ReadingMaterialBookDeletionDoesNotGuessDeviceOrAmbiguousTitleTargets() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadExportNotesAsync(scope);
        Assert.All(scope.Window.ReadingMaterialGroups, group => Assert.False(group.CanDeleteBook));
        var (book, other) = await LoadBookDeletionNotes(scope);
        var library = scope.Field<IBookLibraryService>("_library");
        await library.RenameBookAsync(other, "Deletion target");
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        var group = Assert.Single(scope.Window.ReadingMaterialGroups,
            candidate => candidate.Items.SelectMany(item => item.SourceItems).Any(item => item.LocalAnnotation?.BookId == book));
        Assert.False(group.CanDeleteBook);
        await scope.Call<Task>("DeleteReadingMaterialBookAsync", group);
        Assert.False(scope.Get<Control>("ConfirmationOverlay").IsVisible);
        Assert.NotNull(await library.GetBookAsync(book));
        Assert.NotNull(await library.GetBookAsync(other));
    });

    [Fact]
    public Task ReadingMaterialBookTitleReusesShelfEllipsisToolTipAndTracksResize() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (book, other) = await LoadBookDeletionNotes(scope);
        var title = "LMX2594\t15-GHz Wideband PLLATINUM RF Synthesizer\r\nWith Phase Synchronization and JESD204B Support datasheet (Rev. C)";
        await scope.Field<IBookLibraryService>("_library").RenameBookAsync(book, title);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        scope.Window.Width = 1024;
        await Render();
        var group = Assert.Single(scope.Window.ReadingMaterialGroups, candidate => candidate.LocalBookId == book);
        var row = ReadingMaterialBookRow(scope, group);
        var block = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), candidate => candidate.Tag is string);
        Assert.Equal(TextWrapping.NoWrap, block.TextWrapping);
        Assert.Equal(1, block.MaxLines);
        Assert.Equal(TextTrimming.CharacterEllipsis, block.TextTrimming);
        Assert.Single(block.TextLayout.TextLines);
        Assert.DoesNotContain('\n', block.Text!);
        Assert.DoesNotContain('\t', block.Text!);
        Assert.True(block.TextLayout.TextLines[0].HasCollapsed);
        AssertFullTip(block, group.DisplayBookTitle);
        ToolTip.SetShowDelay(block, 0);
        ToolTip.SetBetweenShowDelay(block, 0);
        var point = block.TranslatePoint(new Point(block.Bounds.Width / 2, block.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseMove(point);
        await Until(() => ToolTip.GetIsOpen(block));
        await Render();
        Capture(scope.Window, "notes-long-title-full-tooltip");
        scope.Window.Width = 1920;
        await Render();
        Assert.False(block.TextLayout.TextLines[0].HasCollapsed);
        Assert.Null(ToolTip.GetTip(block));
        Assert.False(ToolTip.GetIsOpen(block));
        var shortGroup = Assert.Single(scope.Window.ReadingMaterialGroups, candidate => candidate.LocalBookId == other);
        var shortTitle = Assert.Single(ReadingMaterialBookRow(scope, shortGroup).GetVisualDescendants().OfType<TextBlock>(), candidate => candidate.Tag is string);
        Assert.Null(ToolTip.GetTip(shortTitle));
        Assert.False(shortTitle.TextLayout.TextLines[0].HasCollapsed);
    });

    private static Border ReadingMaterialBookGroup(Border row) =>
        row.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("readingMaterialBookGroup"));

    private static Border ReadingMaterialBookRow(TestWindow scope, Stage3ReadingMaterialGroupViewModel group) =>
        Assert.Single(scope.Get<Grid>("ReadingMaterialsPage").GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("readingMaterialBookRow") && ReferenceEquals(border.DataContext, group));

    private static async Task<(Guid Book, Guid Other)> LoadBookDeletionNotes(TestWindow scope)
    {
        var ids = new List<Guid>();
        var reader = scope.Field<ReaderDataService>("_readerData");
        foreach (var title in new[] { "Deletion target", "Other book" })
        {
            var book = Guid.NewGuid();
            var file = Guid.NewGuid();
            ids.Add(book);
            await using (var connection = new SqliteConnection($"Data Source={scope.Paths.Database}"))
            {
                await connection.OpenAsync();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO Books(Id, Title, Authors, CreatedAt, UpdatedAt) VALUES($book, $title, 'Author', $time, $time);
                    INSERT INTO BookFiles(Id, BookId, Format, RelativePath, Size, Sha256) VALUES($file, $book, 'epub', $file, 1, $file);
                    """;
                command.Parameters.AddWithValue("$book", book.ToString());
                command.Parameters.AddWithValue("$file", file.ToString());
                command.Parameters.AddWithValue("$title", title);
                command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
                await command.ExecuteNonQueryAsync();
            }
            await reader.SaveAnnotationAsync(new ReaderAnnotation { BookId = book, BookFileId = file, ChapterPath = "chapter.xhtml", SelectedText = "delete target", StartOffset = 0, EndOffset = 10 });
            await reader.SaveAnnotationAsync(new ReaderAnnotation { BookId = book, BookFileId = file, ChapterPath = "chapter.xhtml", SelectedText = "hidden", Note = "a note", StartOffset = 10, EndOffset = 20 });
            await reader.SaveBookReflectionAsync(new ReaderBookReflection { BookId = book, Content = "reflection" });
            await reader.SaveBookmarkAsync(new ReaderBookmark { BookId = book, BookFileId = file, ChapterPath = "chapter.xhtml", Title = "bookmark" });
            await reader.SaveProgressAsync(new ReaderProgressRow(book, file, "chapter.xhtml", null, 0, 0, 10, 0, DateTimeOffset.UtcNow));
        }
        // The target query must select only the target's visible annotation.
        var otherAnnotation = (await reader.GetAllAnnotationsAsync()).First(item => item.BookId == ids[1] && item.Note.Length == 0);
        otherAnnotation.SelectedText = "other highlight";
        await reader.SaveAnnotationAsync(otherAnnotation);
        scope.Call("ShowStage3Page", scope.Get<Grid>("ReadingMaterialsPage"), null);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Render();
        return (ids[0], ids[1]);
    }
}
