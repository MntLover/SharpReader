using System.ComponentModel;
using Libzora.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Libzora.McpServer;

public sealed record McpTrashList(int Total, IReadOnlyList<LibraryTrashItem> Items, int Offset, bool HasMore);
public sealed record McpTrashRestore(LibraryTrashItem Item, bool DryRun, bool Restored);

public sealed partial class LibzoraMcpTools
{
    [McpServerTool(Name = "list_trash", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("List library trash summaries, without paths or stored snapshots. Use offset to fetch later pages.")]
    public async Task<McpTrashList> ListTrashAsync(int limit = 100, CancellationToken cancellationToken = default,
        [Description("Zero-based number of items to skip. Defaults to 0.")] int offset = 0)
    {
        if (limit is < 1 or > 200) throw new McpException("limit must be between 1 and 200.");
        if (offset < 0) throw new McpException("offset must be non-negative.");
        var items = await _library.GetTrashItemsAsync(cancellationToken);
        var page = items.Skip(offset).Take(limit).ToArray();
        return new McpTrashList(items.Count, page, offset, (long)offset + page.Length < items.Count);
    }

    [McpServerTool(Name = "restore_trash_item", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Preview or restore one trash item. Execution requires dryRun=false and confirm=true; the library rejects conflicting restores.")]
    public async Task<McpTrashRestore> RestoreTrashItemAsync(string trashItemId, bool dryRun = true, bool confirm = false,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(trashItemId, out var id) || id == Guid.Empty)
            throw new McpException("trashItemId must be a valid GUID.");
        if (!dryRun && !confirm) throw new McpException("Set confirm=true to restore this item.");
        var items = await _library.GetTrashItemsAsync(cancellationToken);
        var item = items.FirstOrDefault(entry => entry.Id == id)
            ?? throw new McpException("Trash item was not found.");
        if (!dryRun) await _library.RestoreTrashItemAsync(id, cancellationToken);
        return new McpTrashRestore(item, dryRun, !dryRun);
    }
}
