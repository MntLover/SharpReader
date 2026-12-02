using Libzora.Core;

namespace Libzora.Infrastructure;

public sealed partial class SqliteBookLibraryService
{
    public async Task<BookMetadataPatchResult> PatchMetadataAsync(
        Guid bookId, BookMetadataPatch patch, bool dryRun = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.Title is null && patch.Authors is null && patch.Tags is null && patch.Favorite is null && patch.ReadingStatus is null)
            throw new ArgumentException("At least one metadata field is required.", nameof(patch));
        var title = patch.Title?.Trim();
        if (title is not null && (title.Length == 0 || title.Length > 240))
            throw new ArgumentException("Title must contain 1-240 characters.", nameof(patch));
        if (patch.Authors?.Length > 2000 || patch.Tags?.Length > 2000)
            throw new ArgumentException("Authors and tags must each be at most 2000 characters.", nameof(patch));
        if (patch.ReadingStatus is { } status && !Enum.IsDefined(status))
            throw new ArgumentException("Invalid reading status.", nameof(patch));

        using var processLease = await AppDataProcessLock.AcquireAsync(_paths, cancellationToken);
        await _databaseGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            var book = await ReadBookByIdAsync(connection, bookId, cancellationToken)
                ?? throw new FileNotFoundException("Book not found.");
            var before = Snapshot(book);
            book.Title = title ?? book.Title;
            book.Authors = patch.Authors?.Trim() ?? book.Authors;
            book.Tags = patch.Tags?.Trim() ?? book.Tags;
            book.IsFavorite = patch.Favorite ?? book.IsFavorite;
            book.ReadingStatus = patch.ReadingStatus ?? book.ReadingStatus;
            var after = Snapshot(book);
            var changed = before != after;
            if (!dryRun && changed)
            {
                book.UpdatedAt = DateTimeOffset.UtcNow;
                await UpdateBookRowAsync(connection, book, cancellationToken);
                NotifyDataChanged();
            }
            return new BookMetadataPatchResult(bookId, dryRun, !dryRun && changed, before, after);
        }
        finally { _databaseGate.Release(); }
    }

    private static BookMetadataPatchValues Snapshot(Book book) =>
        new(book.Title, book.Authors, book.Tags, book.IsFavorite, book.ReadingStatus);
}
