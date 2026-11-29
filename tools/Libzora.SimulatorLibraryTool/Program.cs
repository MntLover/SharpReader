using System.Security.Cryptography;
using System.Text;
using Libzora.Core;
using Libzora.Infrastructure;

// Conflict/status copy resolves through UiText, which needs the legacy code
// pages the iOS host registers at startup; a console host must do the same.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

// Seeds an installed app's data root (…/Documents/Libzora) from the
// maintainer's local book and dictionary collection. Both imports go through
// the app's own services, so covers, metadata, lookup indexes and rich HTML
// are produced exactly as they are when the user imports from the UI.
if (args.Length != 3)
    throw new ArgumentException("Usage: libzora-simulator-library <library-root> <books-root> <dictionaries-root>");
var paths = new AppPaths(Path.GetFullPath(args[0]));
var booksRoot = Path.GetFullPath(args[1]);
var dictionariesRoot = Path.GetFullPath(args[2]);
paths.EnsureDirectories();
Console.WriteLine($"ROOT data={paths.Data} library={paths.Library}");

var library = new SqliteBookLibraryService(paths, new BookMetadataService());
await library.InitializeAsync();

var bookSources = EnumerateSources(booksRoot)
    .Where(path => BookExtensions.Value.Contains(Path.GetExtension(path)))
    .OrderBy(path => path, StringComparer.Ordinal)
    .ToArray();
var importedBooks = 0;
var skippedBooks = 0;
var failedBooks = 0;
foreach (var source in bookSources)
{
    var hash = await HashAsync(source);
    var before = await library.GetBookCountAsync();
    var result = await library.ImportAsync([source],
        conflictResolver: _ => Task.FromResult(ImportConflictResolution.KeepSeparate));
    var item = result.Items.Single();
    var after = await library.GetBookCountAsync();
    if (!item.Succeeded)
    {
        failedBooks++;
        Console.WriteLine($"BOOK_FAILED {Path.GetFileName(source)}: {item.Message}");
    }
    else if (after == before)
    {
        skippedBooks++;
        Console.WriteLine($"BOOK_PRESENT {Path.GetFileName(source)} ({hash[..12]}) {item.Message}");
    }
    else
    {
        importedBooks++;
        Console.WriteLine($"BOOK_IMPORTED {Path.GetFileName(source)} {item.Message}");
    }
}

var dictionaries = new DictionaryService(paths);
var existingNames = (await dictionaries.ListAsync())
    .Select(item => item.Name.Trim())
    .ToHashSet(StringComparer.OrdinalIgnoreCase);
var importedDictionaries = 0;
var skippedDictionaries = 0;
var failedDictionaries = 0;
var dictionarySources = EnumerateSources(dictionariesRoot)
    .Where(path => Path.GetExtension(path).Equals(".mdx", StringComparison.OrdinalIgnoreCase))
    .OrderBy(path => path, StringComparer.Ordinal)
    .ToArray();
foreach (var source in dictionarySources)
{
    var name = Path.GetFileNameWithoutExtension(source);
    if (existingNames.Contains(name))
    {
        skippedDictionaries++;
        Console.WriteLine($"DICTIONARY_PRESENT {name}");
        continue;
    }
    try
    {
        var definition = await dictionaries.ImportAsync(source);
        existingNames.Add(definition.Name.Trim());
        importedDictionaries++;
        Console.WriteLine($"DICTIONARY_IMPORTED {definition.Name} ({definition.EntryCount} entries)");
    }
    catch (Exception exception)
    {
        failedDictionaries++;
        Console.WriteLine($"DICTIONARY_FAILED {name}: {exception.Message}");
    }
}

Console.WriteLine($"BOOKS total={bookSources.Length} imported={importedBooks} present={skippedBooks} failed={failedBooks}");
Console.WriteLine($"DICTIONARIES total={dictionarySources.Length} imported={importedDictionaries} present={skippedDictionaries} failed={failedDictionaries}");
return failedBooks + failedDictionaries == 0 ? 0 : 1;

static IEnumerable<string> EnumerateSources(string root)
{
    if (!Directory.Exists(root)) return [];
    return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Where(path => !Path.GetFileName(path).StartsWith('.'));
}

static async Task<string> HashAsync(string path)
{
    await using var stream = File.OpenRead(path);
    return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
}

internal static class BookExtensions
{
    public static readonly HashSet<string> Value = new(StringComparer.OrdinalIgnoreCase)
    {
        ".epub", ".pdf", ".txt", ".mobi", ".azw", ".azw3", ".prc"
    };
}
