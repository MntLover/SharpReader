using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Libzora.Tests;

public sealed class BookDeletionTests
{
    [Fact]
    public async Task CompleteDeletionRemovesAllBookAndFileRelationsAndPreservesOtherBook()
    {
        await using var fixture = await Fixture.Create();
        var before = await fixture.Snapshot(fixture.OtherBook);
        Assert.Equal(new BookDeletionSummary(1, 2, 1, 1), await fixture.Library.GetDeletionSummaryAsync(fixture.Book));
        await fixture.Library.DeleteAsync(fixture.Book, BookDeletionMode.DeleteAllRelatedData);
        Assert.Null(await fixture.Library.GetBookAsync(fixture.Book));
        await fixture.AssertNoRelatedRows();
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(await fixture.Snapshot(fixture.OtherBook)));
        var trash = Assert.Single(await fixture.Library.GetTrashItemsAsync());
        Assert.Equal(fixture.Book, trash.BookId);
        Assert.False(File.Exists(fixture.BookPath));
        Assert.True(File.Exists(fixture.OtherPath));
        Assert.Equal(0, await fixture.Scalar("SELECT COUNT(*) FROM BookContentFts WHERE BookContentFts MATCH 'removedword';"));
        Assert.Equal(1, await fixture.Scalar("SELECT COUNT(*) FROM BookContentFts WHERE BookContentFts MATCH 'retainedword';"));
        Assert.Equal(0, await fixture.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check;"));
        await fixture.Library.RestoreTrashItemAsync(trash.Id);
        Assert.NotNull(await fixture.Library.GetBookAsync(fixture.Book));
        Assert.True(File.Exists(fixture.BookPath));
        Assert.Equal(new BookDeletionSummary(0, 0, 0, 0), await fixture.Library.GetDeletionSummaryAsync(fixture.Book));
    }

    [Fact]
    public async Task FailureRollsBackBookReaderRelationsTrashAndFileMoves()
    {
        await using var fixture = await Fixture.Create();
        var before = await fixture.Snapshot(fixture.Book);
        var notifications = 0;
        fixture.Library.DataChanged += (_, _) => notifications++;
        await fixture.Execute("CREATE TRIGGER FailBookDeletion BEFORE DELETE ON ReaderProgress BEGIN SELECT RAISE(ABORT, 'injected failure'); END;");
        await Assert.ThrowsAsync<SqliteException>(() => fixture.Library.DeleteAsync(fixture.Book, BookDeletionMode.DeleteAllRelatedData));
        Assert.NotNull(await fixture.Library.GetBookAsync(fixture.Book));
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(await fixture.Snapshot(fixture.Book)));
        Assert.Empty(await fixture.Library.GetTrashItemsAsync());
        Assert.True(File.Exists(fixture.BookPath));
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task ExistingDeletedBookCanClearResidualDataWithoutPurgingTrash()
    {
        await using var fixture = await Fixture.Create();
        await fixture.Library.DeleteAsync(fixture.Book);
        var trash = Assert.Single(await fixture.Library.GetTrashItemsAsync());
        Assert.Equal(new BookDeletionSummary(1, 2, 1, 1), await fixture.Library.GetDeletionSummaryAsync(fixture.Book));
        await fixture.Library.DeleteAsync(fixture.Book, BookDeletionMode.DeleteAllRelatedData);
        await fixture.AssertNoRelatedRows();
        Assert.Equal(trash, Assert.Single(await fixture.Library.GetTrashItemsAsync()));
        Assert.NotNull(await fixture.Library.GetBookAsync(fixture.OtherBook));
    }

    [Fact]
    public async Task CancellationDoesNotDeleteDataOrMoveFiles()
    {
        await using var fixture = await Fixture.Create();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Library.DeleteAsync(fixture.Book, BookDeletionMode.DeleteAllRelatedData, cancellation.Token));
        Assert.NotNull(await fixture.Library.GetBookAsync(fixture.Book));
        Assert.True(File.Exists(fixture.BookPath));
        Assert.Empty(await fixture.Library.GetTrashItemsAsync());
    }

    private sealed class Fixture(string root, AppPaths paths, SqliteBookLibraryService library) : IAsyncDisposable
    {
        public Guid Book { get; } = Guid.NewGuid();
        public Guid OtherBook { get; } = Guid.NewGuid();
        public Guid FileId { get; } = Guid.NewGuid();
        public Guid OtherFileId { get; } = Guid.NewGuid();
        public SqliteBookLibraryService Library => library;
        public string BookPath => Path.Combine(paths.Library, Book.ToString("N"), "book.epub");
        public string OtherPath => Path.Combine(paths.Library, OtherBook.ToString("N"), "book.epub");

        public static async Task<Fixture> Create()
        {
            var root = TestHelpers.CreateTempDirectory();
            var paths = new AppPaths(Path.Combine(root, "app"));
            var library = new SqliteBookLibraryService(paths, new BookMetadataService());
            await library.InitializeAsync();
            await new ReaderDataService(paths).InitializeAsync();
            var fixture = new Fixture(root, paths, library);
            await fixture.Seed(fixture.Book, fixture.FileId, "removedword", fixture.BookPath);
            await fixture.Seed(fixture.OtherBook, fixture.OtherFileId, "retainedword", fixture.OtherPath);
            return fixture;
        }

        private async Task Seed(Guid book, Guid file, string word, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, word);
            await using var connection = await Open();
            using var command = connection.CreateCommand();
            command.Parameters.AddWithValue("$book", book.ToString());
            command.Parameters.AddWithValue("$file", file.ToString());
            command.Parameters.AddWithValue("$word", word);
            command.Parameters.AddWithValue("$path", Path.GetRelativePath(paths.Data, path));
            command.CommandText = """
                INSERT INTO Books(Id, Title, Authors, CreatedAt, UpdatedAt) VALUES($book, $word, 'Author', '2026-01-01', '2026-01-01');
                INSERT INTO BookFiles(Id, BookId, Format, RelativePath, Size, Sha256) VALUES($file, $book, 'epub', $path, 10, $word);
                INSERT INTO BookCollectionItems SELECT Id, $book, '2026-01-01' FROM BookCollections LIMIT 1;
                INSERT INTO ReaderAnnotations(Id, BookId, BookFileId, ChapterPath, StartOffset, EndOffset, SelectedText, CreatedAt, UpdatedAt)
                    VALUES($book || '-annotation', $book, $file, 'chapter.xhtml', 0, 2, 'hi', '2026-01-01', '2026-01-01');
                INSERT INTO ReaderAnnotations(Id, BookId, BookFileId, ChapterPath, StartOffset, EndOffset, SelectedText, Note, CreatedAt, UpdatedAt)
                    VALUES($book || '-note', $book, $file, 'chapter.xhtml', 2, 4, 'hi', 'note', '2026-01-01', '2026-01-01');
                INSERT INTO ReaderBookReflections VALUES($book, 'reflection', '2026-01-01', '2026-01-01');
                INSERT INTO ReaderBookmarks(Id, BookId, BookFileId, ChapterPath, CreatedAt)
                    VALUES($book || '-bookmark', $book, $file, 'chapter.xhtml', '2026-01-01');
                INSERT INTO ReaderProgress(BookFileId, BookId, ChapterPath, UpdatedAt) VALUES($file, $book, 'chapter.xhtml', '2026-01-01');
                INSERT INTO ReaderLayoutSettings(BookFileId, BookId, UpdatedAt) VALUES($file, $book, '2026-01-01');
                INSERT INTO ReaderSyncedPositionMarkers(BookFileId, BookId, ChapterPath, SyncedAt) VALUES($file, $book, 'chapter.xhtml', '2026-01-01');
                INSERT INTO ReaderReadingStats(BookFileId, BookId, CumulativeSeconds, UpdatedAt) VALUES($file, $book, 10, '2026-01-01');
                INSERT INTO ReaderReadingSessions(BookId, BookFileId, ActiveSeconds, RecordedAt) VALUES($book, $file, 10, '2026-01-01');
                INSERT INTO S3SyncReadingTimeCounters(BookFileId, DeviceId, Seconds) VALUES($file, 'device', 10);
                INSERT INTO S3SyncReadingDayCounters(BookFileId, ReadingDate, DeviceId, Seconds) VALUES($file, '2026-01-01', 'device', 10);
                CREATE TABLE IF NOT EXISTS ReaderCompletions(BookId TEXT, BookFileId TEXT);
                INSERT INTO ReaderCompletions VALUES($book, $file);
                INSERT INTO BookContentChunks(BookId, BookFileId, SourceHash, ChapterIndex, ChunkIndex, ChapterTitle, ChapterPath, StartOffset, EndOffset, Content)
                    VALUES($book, $file, 'hash', 0, 0, 'title', 'chapter.xhtml', 0, 10, $word);
                INSERT INTO BookChunkEmbeddings(ChunkId, BookId, BookFileId, SourceHash, Embedding, EmbeddingModel, EmbeddingDimension, UpdatedAt)
                    VALUES(last_insert_rowid(), $book, $file, 'hash', X'0000', 'test', 1, '2026-01-01');
                INSERT INTO BookContentIndexStates(BookFileId, SourceHash, TextExtractionVersion, UpdatedAt) VALUES($file, 'hash', 2, '2026-01-01');
                INSERT INTO BookContentIndexChapters VALUES($file, 'hash', 2, 0, '2026-01-01');
                """;
            await command.ExecuteNonQueryAsync();
        }

        public async Task AssertNoRelatedRows()
        {
            var snapshot = await Snapshot(Book);
            Assert.All(snapshot.Values, rows => Assert.Empty(rows));
        }

        // Inspect every relation, not just an implementation-owned allowlist, so
        // adding a new book/file table makes incomplete cleanup fail this test.
        public async Task<SortedDictionary<string, string[]>> Snapshot(Guid book)
        {
            await using var connection = await Open();
            var tables = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name <> 'LibraryTrash' ORDER BY name;";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
            }
            var snapshot = new SortedDictionary<string, string[]>();
            foreach (var table in tables)
            {
                var columns = new List<string>();
                using var command = connection.CreateCommand();
                command.CommandText = $"PRAGMA table_info(\"{table}\");";
                await using (var reader = await command.ExecuteReaderAsync())
                    while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
                var filter = columns.Contains("BookId") ? "BookId=$book"
                    : columns.Contains("BookFileId") ? "BookFileId=$file"
                    : table == "ReadingMaterialBooks" ? "Id=$book" : null;
                if (filter is null) continue;
                command.CommandText = $"SELECT * FROM \"{table}\" WHERE {filter} ORDER BY 1;";
                command.Parameters.AddWithValue("$book", book.ToString());
                command.Parameters.AddWithValue("$file", (book == Book ? FileId : OtherFileId).ToString());
                var rows = new List<string>();
                await using (var reader = await command.ExecuteReaderAsync())
                    while (await reader.ReadAsync())
                        rows.Add(JsonSerializer.Serialize(Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
                snapshot[table] = rows.ToArray();
            }
            return snapshot;
        }

        public async Task<long> Scalar(string sql)
        {
            await using var connection = await Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }
        public async Task Execute(string sql)
        {
            await using var connection = await Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        private async Task<SqliteConnection> Open()
        {
            var connection = new SqliteConnection($"Data Source={paths.Database};Foreign Keys=True");
            await connection.OpenAsync();
            return connection;
        }
        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            TestHelpers.TryDelete(root);
            return ValueTask.CompletedTask;
        }
    }
}
