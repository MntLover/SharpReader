using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;

if (args.Length != 3)
    throw new ArgumentException("Usage: harness <isolated-library-root> <source-manifest.json> <results.json>");
var sources = JsonSerializer.Deserialize<List<BookSource>>(await File.ReadAllTextAsync(args[1]))
    ?? throw new InvalidDataException("Source manifest is missing.");
var root = Path.GetFullPath(args[0]);
var paths = new AppPaths(root);
var library = new SqliteBookLibraryService(paths, new BookMetadataService());
await library.InitializeAsync();
var indexed = new Dictionary<Guid, int>();
var results = new List<Imported>();
foreach (var source in sources)
{
    var result = await library.ImportAsync([source.Path],
        conflictResolver: _ => Task.FromResult(ImportConflictResolution.KeepSeparate));
    var item = result.Items.Single();
    if (item.Succeeded && item.BookId is { } id)
    {
        if (!indexed.TryGetValue(id, out var index))
        {
            index = indexed.Count + 1;
            indexed[id] = index;
            var book = await library.GetBookAsync(id) ?? throw new InvalidDataException("Imported book is missing.");
            book.Title = $"T{index:D3} · {book.Title}";
            await library.UpdateMetadataAsync(book);
        }
        results.Add(new Imported(source.Source, source.Group, true, id, index, item.Message));
        Console.WriteLine($"IMPORTED index={index:D3} format={System.IO.Path.GetExtension(source.Path)}");
    }
    else
    {
        results.Add(new Imported(source.Source, source.Group, false, null, null, item.Message));
        Console.WriteLine($"IMPORT_FAILED format={System.IO.Path.GetExtension(source.Path)}");
    }
    await File.WriteAllTextAsync(args[2], JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
}
Console.WriteLine($"IMPORTED_SOURCES={results.Count(row => row.Succeeded)} UNIQUE_BOOKS={indexed.Count} FAILED={results.Count(row => !row.Succeeded)}");

internal sealed record BookSource(string Path, string Source, string Group);
internal sealed record Imported(string Source, string Group, bool Succeeded, Guid? BookId, int? Index, string? Message);
