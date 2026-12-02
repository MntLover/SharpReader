using System.ComponentModel;
using Libzora.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Libzora.McpServer;

public sealed partial class LibzoraMcpTools
{
    [McpServerTool(Name = "update_book_metadata", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Preview or update selected metadata fields. Omitted fields remain unchanged. Execution requires dryRun=false and confirm=true.")]
    public async Task<BookMetadataPatchResult> UpdateBookMetadataAsync(
        string bookId, string? title = null, string? authors = null, string? tags = null,
        bool? favorite = null, string? readingStatus = null, bool dryRun = true, bool confirm = false,
        CancellationToken cancellationToken = default)
    {
        LibraryReadingStatus? status = null;
        if (readingStatus is not null)
        {
            if (!Enum.TryParse<LibraryReadingStatus>(readingStatus, true, out var parsed)
                || !Enum.IsDefined(parsed) || !Enum.GetNames<LibraryReadingStatus>().Any(name => name.Equals(readingStatus, StringComparison.OrdinalIgnoreCase)))
                throw new McpException("readingStatus must be Unread, Reading, or Finished.");
            status = parsed;
        }
        if (!dryRun && !confirm) throw new McpException("Set confirm=true to apply this update.");
        try
        {
            return await _library.PatchMetadataAsync(ParseBookId(bookId),
                new BookMetadataPatch(title, authors, tags, favorite, status), dryRun, cancellationToken);
        }
        catch (ArgumentException exception) { throw new McpException(exception.Message); }
    }
}
