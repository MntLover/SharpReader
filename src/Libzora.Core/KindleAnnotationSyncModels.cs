namespace Libzora.Core;

public enum KindleAnnotationSyncStage
{
    ReadingDevice, MatchingBooks, ProcessingBooks, ReadingBook,
    ImportingToComputer, PreparingWrite, BackingUp, WritingToDevice,
    Verifying, Ready, Completed
}

public sealed record KindleAnnotationSyncProgress(
    KindleAnnotationSyncStage Stage,
    long Completed = 0,
    long Total = 0,
    string? BookTitle = null)
{
    public double? Percentage => Total > 0
        ? Math.Clamp(100d * Completed / Total, 0, 100) : null;
}

public sealed record KindleAnnotationBookIdentity(
    string BookId,
    string? Asin,
    string? Guid);

public sealed record KindleAnnotationRecord(
    string AnnotationId,
    KindleAnnotationBookIdentity Book,
    int Dataset,
    KindleClippingType Type,
    long Start,
    long End,
    long CreatedTime,
    long ModifiedTime,
    string NoteText,
    string SerializedPayload,
    string BookTitle = "")
{
    public DateTimeOffset CreatedAt => DateTimeOffset.FromUnixTimeMilliseconds(CreatedTime);
    public DateTimeOffset UpdatedAt => DateTimeOffset.FromUnixTimeMilliseconds(ModifiedTime);
}

public sealed record KindleAnnotationSnapshot(
    string DatabaseRelativePath,
    string Sha256,
    IReadOnlyList<KindleAnnotationRecord> Records);

public sealed record KindleAnnotationMutation(
    string AnnotationId,
    string BookId,
    int Dataset,
    long Start,
    long End,
    long CreatedTime,
    long ModifiedTime,
    string NoteText,
    string SerializedPayload);

public sealed record KindleAnnotationWriteResult(
    int UpsertedRows,
    string PreviousSha256,
    string NewSha256,
    string? LocalBackupPath,
    string? DeviceBackupPath);

public sealed record KindleAnnotationBackupEntry(
    string LocalBackupPath,
    string DatabaseRelativePath,
    string Sha256,
    DateTimeOffset CreatedAt,
    string DeviceName,
    long FileSizeBytes,
    string? DeviceBackupPath = null,
    string? Reason = null);

public sealed record KindleAnnotationRestoreResult(
    string RestoredFromPath,
    string RestoredSha256,
    string PreviousSha256,
    string? PreRestoreLocalBackupPath,
    string? PreRestoreDeviceBackupPath);

public enum KindleSyncDiffDirection
{
    ToComputer,
    ToDevice
}

public enum KindleSyncDiffItemKind
{
    Highlight,
    Note,
    Bookmark
}

public sealed record KindleAnnotationSyncDiffDetail(
    KindleSyncDiffDirection Direction,
    KindleSyncDiffItemKind ItemKind,
    string Excerpt,
    string? Note = null,
    bool IsNoteUpdate = false);

public sealed record KindleAnnotationSyncBookSummary(
    Guid LocalBookId,
    string LocalTitle,
    string DeviceTitle,
    string DeviceRelativePath,
    int LocalCount,
    int DeviceCount,
    int ChangesToComputer,
    int ChangesToDevice,
    int UnsupportedCount,
    int LocalBookmarkCount = 0,
    int DeviceBookmarkCount = 0,
    int BookmarksToComputer = 0,
    int BookmarksToDevice = 0,
    IReadOnlyList<KindleAnnotationSyncDiffDetail>? DiffDetails = null);

public sealed record KindleAnnotationSkippedBook(string Title, bool IsPdf = false);

/// <summary>A proven display-only correspondence; neither underlying record is changed.</summary>
public sealed record KindleReadingMaterialMatch(
    Guid LocalBookId, Guid LocalRecordId, KindleClippingType Type, string DeviceClippingId);

public enum KindleClippingTextFailure
{
    None,
    MissingEdition,
    BookUnreadable,
    InvalidPosition
}

public sealed record KindleAnnotationSyncPreview(
    bool HasChanges,
    string Signature,
    IReadOnlyList<KindleAnnotationSyncBookSummary> Books,
    int ComparedBookCount = 0,
    int SkippedBookCount = 0,
    IReadOnlyList<KindleAnnotationSkippedBook>? SkippedBooks = null)
{
    public int DifferenceCount => Books.Sum(book => book.ChangesToComputer + book.ChangesToDevice);
    public int BookmarkDifferenceCount => Books.Sum(book => book.BookmarksToComputer + book.BookmarksToDevice);
    public int BookCount => Books.Count(book => book.ChangesToComputer + book.ChangesToDevice > 0);
    public int UnsupportedCount => Books.Sum(book => book.UnsupportedCount);
}

public sealed record KindleAnnotationSyncResult(
    int BooksSynchronized,
    int ChangesToComputer,
    int ChangesToDevice,
    int UnsupportedCount,
    string? LocalBackupPath,
    string? DeviceBackupPath,
    int SkippedBookCount = 0,
    int BookmarksToComputer = 0,
    int BookmarksToDevice = 0,
    IReadOnlyList<KindleAnnotationSkippedBook>? SkippedBooks = null);

/// <summary>A failed union sync can still have committed computer-side changes.</summary>
public sealed class KindleAnnotationSyncException(int changesToComputer, Exception innerException)
    : IOException(innerException.Message, innerException)
{
    public int ChangesToComputer { get; } = changesToComputer;
}

internal sealed record KindleAnnotationSyncPreparedEntry(
    KindleAnnotationRecord Record,
    string SelectedText,
    string? ParentHighlightId);
