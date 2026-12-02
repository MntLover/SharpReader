using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Infrastructure.Plugins;

namespace Libzora.Tests;

public sealed class BookMetadataPatchTests
{
    [Fact]
    public async Task PreviewAndConcurrentPatchesPreserveUnspecifiedFields()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var paths = new AppPaths(Path.Combine(root, "app"));
            var library = new SqliteBookLibraryService(paths, new BookMetadataService());
            await library.InitializeAsync();
            await library.ImportAsync([Libzora.TestFixtures.PdfFixture.Write(root)]);
            var original = Assert.Single(await library.SearchAsync());
            var notifications = 0;
            library.DataChanged += (_, _) => Interlocked.Increment(ref notifications);

            var preview = await library.PatchMetadataAsync(original.Id, new BookMetadataPatch(Title: "Preview"));
            Assert.False(preview.Applied);
            Assert.Equal("Preview", preview.After.Title);
            Assert.Equal(original.Title, (await library.GetBookAsync(original.Id))!.Title);
            Assert.Equal(0, notifications);

            var secondLibrary = new SqliteBookLibraryService(paths, new BookMetadataService());
            await secondLibrary.InitializeAsync();
            secondLibrary.DataChanged += (_, _) => Interlocked.Increment(ref notifications);
            await Task.WhenAll(
                library.PatchMetadataAsync(original.Id, new BookMetadataPatch(Authors: "Updated author"), false),
                secondLibrary.PatchMetadataAsync(original.Id, new BookMetadataPatch(Tags: "science", Favorite: true), false));
            var updated = (await library.GetBookAsync(original.Id))!;
            Assert.Equal(original.Title, updated.Title);
            Assert.Equal("Updated author", updated.Authors);
            Assert.Equal("science", updated.Tags);
            Assert.True(updated.IsFavorite);
            Assert.Equal(original.Description, updated.Description);
            Assert.Equal(2, notifications);
            await Assert.ThrowsAsync<ArgumentException>(() => library.PatchMetadataAsync(original.Id, new BookMetadataPatch(Title: " "), false));
            Assert.Equal("Updated author", (await library.GetBookAsync(original.Id))!.Authors);
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Fact]
    public async Task TxtContentUsesReaderChapterOffsets()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var paths = new AppPaths(Path.Combine(root, "app"));
            paths.EnsureDirectories();
            var library = new SqliteBookLibraryService(paths, new BookMetadataService());
            var bookId = Guid.NewGuid();
            var directory = Path.Combine(paths.Library, bookId.ToString("N"));
            Directory.CreateDirectory(directory);
            var source = Path.Combine(directory, "book.txt");
            await File.WriteAllTextAsync(source, "First paragraph.\n\nSecond paragraph.");
            var book = new Book { Id = bookId, Files = [new BookFile { Id = Guid.NewGuid(), BookId = bookId, Format = "txt", RelativePath = Path.GetRelativePath(paths.Data, source) }] };
            var content = new PluginBookContentService(paths, library);
            var outline = await content.GetOutlineAsync(book, null, default);
            Assert.NotEmpty(outline.Chapters);
            var whole = await content.GetChapterTextAsync(book, null, 0, 0, 20000, default);
            Assert.NotEmpty(whole.Text);
            var part = await content.GetChapterTextAsync(book, null, 0, 1, 4, default);
            Assert.Equal(whole.Text.Substring(1, Math.Min(4, whole.Text.Length - 1)), part.Text);
        }
        finally { TestHelpers.TryDelete(root); }
    }
}
