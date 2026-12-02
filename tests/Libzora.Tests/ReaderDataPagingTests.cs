using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Tests;

public sealed class ReaderDataPagingTests
{
    [Fact]
    public async Task BookWidePagesSortBeforeLimitingAndKeepReaderOrder()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var paths = new AppPaths(Path.Combine(root, "app"));
            await new SqliteBookLibraryService(paths, new BookMetadataService()).InitializeAsync();
            var reader = new ReaderDataService(paths);
            await reader.InitializeAsync();
            var bookId = Guid.NewGuid();
            var firstFile = Guid.NewGuid();
            var secondFile = Guid.NewGuid();
            var otherFile = Guid.NewGuid();
            var time = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
            var old = new ReaderAnnotation { BookId = bookId, BookFileId = firstFile, ChapterPath = "a", UpdatedAt = time };
            var newest = new ReaderAnnotation { BookId = bookId, BookFileId = firstFile, ChapterPath = "z", UpdatedAt = time.AddTicks(1) };
            var middle = new ReaderAnnotation { BookId = bookId, BookFileId = secondFile, ChapterPath = "b", UpdatedAt = time.ToOffset(TimeSpan.FromHours(3)) };
            var unrelated = new ReaderAnnotation { BookId = bookId, BookFileId = otherFile, ChapterPath = "x", UpdatedAt = time.AddDays(1) };
            foreach (var annotation in new[] { old, newest, middle, unrelated })
                await reader.SaveAnnotationAsync(annotation);

            var first = await reader.GetAnnotationsPageAsync([firstFile, secondFile], 0, 1);
            var second = await reader.GetAnnotationsPageAsync([firstFile, secondFile], 1, 1);
            var end = await reader.GetAnnotationsPageAsync([firstFile, secondFile], 3, 1);
            Assert.Equal(3, first.TotalCount);
            Assert.Equal(newest.Id, Assert.Single(first.Items).Id);
            Assert.Equal(3, second.TotalCount);
            Assert.NotEqual(newest.Id, Assert.Single(second.Items).Id);
            Assert.Equal(3, end.TotalCount);
            Assert.Empty(end.Items);
            Assert.Equal(old.Id, (await reader.GetAnnotationsAsync(firstFile, limit: 1))[0].Id);

            var laterChapter = new ReaderBookmark { BookId = bookId, BookFileId = firstFile, ChapterIndex = 2, CreatedAt = time };
            var earlierChapter = new ReaderBookmark { BookId = bookId, BookFileId = secondFile, ChapterIndex = 1, CreatedAt = time };
            var other = new ReaderBookmark { BookId = bookId, BookFileId = otherFile, ChapterIndex = 0, CreatedAt = time };
            foreach (var bookmark in new[] { laterChapter, earlierChapter, other })
                await reader.SaveBookmarkAsync(bookmark);
            var bookmarks = await reader.GetBookmarksPageAsync([firstFile, secondFile], 0, 1);
            var nextBookmarks = await reader.GetBookmarksPageAsync([firstFile, secondFile], 1, 1);
            Assert.Equal(2, bookmarks.TotalCount);
            Assert.Equal(earlierChapter.Id, Assert.Single(bookmarks.Items).Id);
            Assert.Equal(laterChapter.Id, Assert.Single(nextBookmarks.Items).Id);
            Assert.Empty((await reader.GetBookmarksPageAsync([], 0, 10)).Items);
        }
        finally { TestHelpers.TryDelete(root); }
    }
}
