namespace Libzora.Core;

/// <summary>Whether removing a book also permanently clears its reading data.</summary>
public enum BookDeletionMode
{
    PreserveReadingMaterials,
    DeleteAllRelatedData
}

/// <summary>Disjoint persisted record counts, independent of the notes page's filters.</summary>
public sealed record BookDeletionSummary(long Annotations, long Notes, long Bookmarks, long Progress)
{
    public long Total => Annotations + Notes + Bookmarks + Progress;
}
