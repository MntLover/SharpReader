namespace Libzora.Core;

/// <summary>Only non-null fields are changed. Empty authors or tags clear those fields.</summary>
public sealed record BookMetadataPatch(string? Title = null, string? Authors = null, string? Tags = null,
    bool? Favorite = null, LibraryReadingStatus? ReadingStatus = null);

public sealed record BookMetadataPatchValues(string Title, string Authors, string Tags, bool Favorite,
    LibraryReadingStatus ReadingStatus);

public sealed record BookMetadataPatchResult(Guid BookId, bool DryRun, bool Applied,
    BookMetadataPatchValues Before, BookMetadataPatchValues After);
