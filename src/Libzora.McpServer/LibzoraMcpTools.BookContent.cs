using System.ComponentModel;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Infrastructure.Plugins;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Libzora.McpServer;

public sealed record McpTextSlice(Guid BookId, Guid? FileId, int? Page, int Offset, int TotalLength, string Text, bool HasMore);
public sealed record McpPdfOutline(Guid BookId, Guid FileId, int PageCount, IReadOnlyList<PdfOutlineItem> Outline);
public sealed record McpReflectionSlice(Guid BookId, Guid? FileId, int? Page, int Offset, int TotalLength, string Text,
    bool HasMore, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed partial class LibzoraMcpTools
{
    private readonly AppPaths? _contentPaths;
    private readonly PluginBookContentService? _bookContent;
    private const int MaximumTextSlice = 20000;

    public LibzoraMcpTools(IBookLibraryService library, ReaderDataService readerData, IKindleDeviceService devices,
        IBookFormatConverter? formatConverter, KindleEmailSettingsStore? emailSettingsStore,
        KindleEmailSender? emailSender, IKindleDeviceService? ejectDevices, AppPaths paths)
        : this(library, readerData, devices, formatConverter, emailSettingsStore, emailSender, ejectDevices)
    {
        _contentPaths = paths ?? throw new ArgumentNullException(nameof(paths));
        _bookContent = new PluginBookContentService(paths, library);
    }

    [McpServerTool(Name = "get_book_outline", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Get reading-order chapters and navigation for a library EPUB, AZW, MOBI or TXT file. Chapter indices are zero-based.")]
    public async Task<PluginBookOutline> GetBookOutlineAsync(string bookId, string? fileId = null, CancellationToken cancellationToken = default)
    {
        var (book, file, _) = await ResolveContentFileAsync(bookId, fileId, false, cancellationToken);
        return await RequireBookContent().GetOutlineAsync(book, file.Id, cancellationToken);
    }

    [McpServerTool(Name = "get_book_chapter_text", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read a bounded slice of chapter BodyText using zero-based chapter and UTF-16 offsets, matching reader annotations.")]
    public async Task<PluginChapterText> GetBookChapterTextAsync(string bookId, int chapterIndex, string? fileId = null,
        int offset = 0, int maxLength = 4000, CancellationToken cancellationToken = default)
    {
        ValidateTextSlice(offset, maxLength);
        if (chapterIndex < 0) throw new McpException("chapterIndex must be non-negative.");
        var (book, file, _) = await ResolveContentFileAsync(bookId, fileId, false, cancellationToken);
        return await RequireBookContent().GetChapterTextAsync(book, file.Id, chapterIndex, offset, maxLength, cancellationToken);
    }

    [McpServerTool(Name = "get_pdf_outline", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Get a library PDF's page count and outline. Page numbers use the PDF reader's existing outline semantics.")]
    public async Task<McpPdfOutline> GetPdfOutlineAsync(string bookId, string? fileId = null, CancellationToken cancellationToken = default)
    {
        var (book, file, path) = await ResolveContentFileAsync(bookId, fileId, true, cancellationToken);
        using var document = new PdfiumDocumentFactory().Open(path);
        var info = document.ReadInfo(cancellationToken);
        return new McpPdfOutline(book.Id, file.Id, info.PageCount, info.Outline);
    }

    [McpServerTool(Name = "get_pdf_page_text", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read a bounded text slice from one PDF page. Page numbers start at 1; offsets are UTF-16 code units.")]
    public async Task<McpTextSlice> GetPdfPageTextAsync(string bookId, int page, string? fileId = null,
        int offset = 0, int maxLength = 4000, CancellationToken cancellationToken = default)
    {
        ValidateTextSlice(offset, maxLength);
        if (page < 1) throw new McpException("page must be at least 1.");
        var (book, file, path) = await ResolveContentFileAsync(bookId, fileId, true, cancellationToken);
        using var document = new PdfiumDocumentFactory().Open(path);
        if (page > document.PageCount) throw new McpException("page exceeds the PDF page count.");
        var text = document.ReadPageText(page, cancellationToken);
        return Slice(book.Id, file.Id, page, text, offset, maxLength);
    }

    [McpServerTool(Name = "get_book_reflection", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read a bounded slice of the book-level reflection; offsets are UTF-16 code units.")]
    public async Task<McpReflectionSlice?> GetBookReflectionAsync(string bookId, int offset = 0, int maxLength = 4000, CancellationToken cancellationToken = default)
    {
        ValidateTextSlice(offset, maxLength);
        var book = await GetBookOrThrowAsync(ParseBookId(bookId), cancellationToken);
        var reflection = await _readerData.GetBookReflectionAsync(book.Id, cancellationToken);
        if (reflection is null) return null;
        var slice = Slice(book.Id, null, null, reflection.Content, offset, maxLength);
        return new McpReflectionSlice(slice.BookId, slice.FileId, slice.Page, slice.Offset, slice.TotalLength,
            slice.Text, slice.HasMore, reflection.CreatedAt, reflection.UpdatedAt);
    }

    private PluginBookContentService RequireBookContent() => _bookContent
        ?? throw new McpException("Book content service is not configured.");

    private async Task<(Book Book, BookFile File, string Path)> ResolveContentFileAsync(
        string bookId, string? fileId, bool pdf, CancellationToken cancellationToken)
    {
        var paths = _contentPaths ?? throw new McpException("Book content service is not configured.");
        var book = await GetBookOrThrowAsync(ParseBookId(bookId), cancellationToken);
        Guid? requested = null;
        if (fileId is not null)
        {
            if (!Guid.TryParse(fileId, out var parsed) || parsed == Guid.Empty)
                throw new McpException("fileId must be a valid file GUID.");
            requested = parsed;
        }
        string[] formats = pdf ? ["pdf"] : ["epub", "azw3", "mobi", "azw", "prc", "txt"];
        var file = requested is { } id ? book.Files.FirstOrDefault(f => f.Id == id)
            : book.Files.OrderBy(f => Array.FindIndex(formats, format => format.Equals(f.Format, StringComparison.OrdinalIgnoreCase)) is var index && index >= 0 ? index : int.MaxValue)
                .FirstOrDefault(f => formats.Contains(f.Format, StringComparer.OrdinalIgnoreCase));
        if (file is null || file.BookId != book.Id || !formats.Contains(file.Format, StringComparer.OrdinalIgnoreCase))
            throw new McpException("No matching file belonging to this book was found.");
        var root = Path.GetFullPath(Path.Combine(paths.Library, book.Id.ToString("N")));
        var full = Path.GetFullPath(_library.GetAbsoluteFilePath(file));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, comparison))
            throw new McpException("The book file is outside its library directory.");
        // Reject links in the book-specific path rather than follow them outside the library.
        try
        {
            if ((File.GetAttributes(paths.Library) & FileAttributes.ReparsePoint) != 0)
                throw new McpException("Linked library directories are not supported.");
            var current = root;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new McpException("Linked book directories are not supported.");
            foreach (var segment in Path.GetRelativePath(root, full).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                current = Path.Combine(current, segment);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new McpException("Linked book files are not supported.");
            }
            if (!File.Exists(full)) throw new McpException("Book file is not available locally.");
        }
        catch (IOException) { throw new McpException("Book file is not available locally."); }
        catch (UnauthorizedAccessException) { throw new McpException("Book file is not available locally."); }
        return (book, file, full);
    }

    private static void ValidateTextSlice(int offset, int maxLength)
    {
        if (offset < 0 || maxLength is < 1 or > MaximumTextSlice)
            throw new McpException($"offset must be non-negative and maxLength must be between 1 and {MaximumTextSlice}.");
    }

    private static McpTextSlice Slice(Guid bookId, Guid? fileId, int? page, string text, int offset, int maxLength)
    {
        offset = Math.Min(offset, text.Length);
        var length = Math.Min(maxLength, text.Length - offset);
        return new McpTextSlice(bookId, fileId, page, offset, text.Length, text.Substring(offset, length), offset + length < text.Length);
    }
}
