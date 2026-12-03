using Libzora.Core;
using Microsoft.Data.Sqlite;

namespace Libzora.Infrastructure;

/// <summary>Explicit, irreversible reading-data removal within the library deletion transaction.</summary>
public sealed partial class SqliteBookLibraryService
{
    // Reader tables deliberately have no Books FK: ordinary shelf deletion retains
    // notes/history. The explicit notes-page action must remove those rows itself.
    private static readonly string[] RelatedBookTables =
    [
        "ReaderAnnotations", "ReaderBookReflections", "ReaderBookmarks", "ReaderProgress",
        "ReaderLayoutSettings", "ReaderSyncedPositionMarkers", "ReaderReadingSessions",
        "ReaderReadingHistory", "ReaderReadingStats", "ReaderCompletions",
        "BookChunkEmbeddings", "BookContentChunks", "BookCollectionItems"
    ];

    private static readonly string[] RelatedFileTables =
    [
        "BookContentIndexStates", "BookContentIndexChapters",
        "S3SyncReadingTimeCounters", "S3SyncReadingDayCounters"
    ];

    public async Task<BookDeletionSummary> GetDeletionSummaryAsync(
        Guid bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        var annotations = await CountBookRowsAsync("ReaderAnnotations", "trim(Note) = ''");
        var notes = await CountBookRowsAsync("ReaderAnnotations", "trim(Note) <> ''")
            + await CountBookRowsAsync("ReaderBookReflections");
        var bookmarks = await CountBookRowsAsync("ReaderBookmarks");
        var progress = await CountBookRowsAsync("ReaderProgress");
        await transaction.CommitAsync(cancellationToken);
        return new BookDeletionSummary(annotations, notes, bookmarks, progress);

        async Task<long> CountBookRowsAsync(string table, string? condition = null)
        {
            if (!await TableExistsAsync(connection, transaction, table, cancellationToken)) return 0;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE BookId = $id"
                + (condition is null ? ";" : $" AND {condition};");
            command.Parameters.AddWithValue("$id", bookId.ToString());
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
        }
    }

    private static async Task DeleteAllRelatedBookDataAsync(
        SqliteConnection connection, SqliteTransaction transaction, Guid bookId,
        CancellationToken cancellationToken)
    {
        // Capture file identities before any delete triggers/FKs remove them. This
        // also finds old-format/orphan records for books already in the trash.
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", bookId.ToString());
        command.CommandText = "CREATE TEMP TABLE DeletedBookFileIds (Id TEXT PRIMARY KEY);";
        await command.ExecuteNonQueryAsync(cancellationToken);
        var tables = new List<string>();
        foreach (var table in RelatedBookTables.Prepend("BookFiles"))
        {
            if (!await TableExistsAsync(connection, transaction, table, cancellationToken)) continue;
            tables.Add(table);
            using var columns = connection.CreateCommand();
            columns.Transaction = transaction;
            columns.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = 'BookFileId';";
            if (Convert.ToInt32(await columns.ExecuteScalarAsync(cancellationToken)) == 0 && table != "BookFiles") continue;
            var fileColumn = table == "BookFiles" ? "Id" : "BookFileId";
            command.CommandText = $"INSERT OR IGNORE INTO DeletedBookFileIds SELECT {fileColumn} FROM {table} WHERE BookId = $id;";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        // A removed format can have only file-keyed index/counter records left.
        command.CommandText = """
            INSERT OR IGNORE INTO DeletedBookFileIds
                SELECT BookFileId FROM LibraryTrash WHERE BookId = $id AND BookFileId IS NOT NULL;
            INSERT OR IGNORE INTO DeletedBookFileIds
                SELECT json_extract(f.value, '$.Id') FROM LibraryTrash t,
                    json_each(CASE WHEN json_valid(t.BookJson) THEN t.BookJson ELSE '{}' END, '$.Files') f
                WHERE t.BookId = $id AND json_extract(f.value, '$.Id') IS NOT NULL;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        foreach (var table in RelatedFileTables)
        {
            if (!await TableExistsAsync(connection, transaction, table, cancellationToken)) continue;
            command.CommandText = $"DELETE FROM {table} WHERE BookFileId IN (SELECT Id FROM DeletedBookFileIds);";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        foreach (var table in tables.Where(table => table != "BookFiles"))
        {
            // BookContentChunks' existing FTS trigger removes its search index;
            // sync deletion triggers remain enabled to record real tombstones.
            command.CommandText = $"DELETE FROM {table} WHERE BookId = $id;";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        command.CommandText = """
            DELETE FROM ReadingMaterialBooks WHERE Id = $id;
            DROP TABLE DeletedBookFileIds;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        // LibraryTrash is intentionally retained: files/metadata are recoverable,
        // not the permanently removed reading data or collection associations.
    }
}
