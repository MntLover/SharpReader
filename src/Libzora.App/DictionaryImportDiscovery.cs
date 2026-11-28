using System.Text;

namespace Libzora;

internal sealed record DictionaryImportDiscoveryResult(
    IReadOnlyList<string> DictionaryFiles,
    IReadOnlyList<string> StylesheetFiles,
    IReadOnlyList<string> CompanionFiles)
{
    private const int MaxListedDictionaries = 8;
    private const int MaxListedStylesheets = 6;
    private const int MaxListedCompanionExamples = 2;

    public string BuildConfirmationMessage(Func<string, object?[], string> localize)
    {
        var lines = new List<string>
        {
            localize("在所选位置发现以下内容：", []),
            string.Empty,
            localize("• 可导入词典（{0} 个）：", [DictionaryFiles.Count])
        };

        foreach (var file in DictionaryFiles.Take(MaxListedDictionaries))
        {
            var ext = Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
            var label = string.IsNullOrEmpty(ext)
                ? Path.GetFileName(file)
                : $"{Path.GetFileName(file)} ({ext})";
            lines.Add($"  - {label}");
        }

        if (DictionaryFiles.Count > MaxListedDictionaries)
        {
            lines.Add(localize("  …等共 {0} 个词典文件", [DictionaryFiles.Count]));
        }

        if (StylesheetFiles.Count > 0)
        {
            lines.Add(localize("• 关联样式表（{0} 个，将一同导入）：", [StylesheetFiles.Count]));
            foreach (var css in StylesheetFiles.Take(MaxListedStylesheets))
            {
                lines.Add($"  - {Path.GetFileName(css)}");
            }
            if (StylesheetFiles.Count > MaxListedStylesheets)
            {
                lines.Add(localize("  …等共 {0} 个样式表", [StylesheetFiles.Count]));
            }
        }

        if (CompanionFiles.Count > 0)
        {
            var sampleNames = string.Join(
                "、",
                CompanionFiles.Take(MaxListedCompanionExamples).Select(Path.GetFileName));
            lines.Add(CompanionFiles.Count <= MaxListedCompanionExamples
                ? localize("• 其他伴随文件（{0}，共 {1} 个）将自动跳过。", [sampleNames, CompanionFiles.Count])
                : localize("• 其他伴随文件（如 {0} 等共 {1} 个）将自动跳过。", [sampleNames, CompanionFiles.Count]));
        }

        lines.Add(string.Empty);
        lines.Add(localize("是否确认导入？", []));
        return string.Join(Environment.NewLine, lines);
    }
}

internal static class DictionaryImportDiscovery
{
    public static DictionaryImportDiscoveryResult Inspect(
        IEnumerable<string> selectedPaths,
        IReadOnlySet<string> supportedDictionaryExtensions)
    {
        var allFiles = LibraryDropImportPolicy.ExpandFiles(selectedPaths);
        var dictionaries = new List<string>();
        var nonDictionaries = new List<string>();

        foreach (var file in allFiles)
        {
            var fileName = Path.GetFileName(file);
            if (string.IsNullOrWhiteSpace(fileName) || fileName.StartsWith('.'))
                continue;

            if (supportedDictionaryExtensions.Contains(Path.GetExtension(file)))
                dictionaries.Add(file);
            else
                nonDictionaries.Add(file);
        }

        var dictionaryDirs = dictionaries
            .Select(Path.GetDirectoryName)
            .Where(dir => !string.IsNullOrWhiteSpace(dir))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // DictionaryService loads up to 32 sibling *.css files from each imported
        // dictionary's directory even when the user picked individual files.
        var stylesheetSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stylesheets = new List<string>();
        foreach (var dir in dictionaryDirs)
        {
            try
            {
                foreach (var cssFile in Directory.EnumerateFiles(dir!, "*.css").Order(StringComparer.Ordinal).Take(32))
                {
                    var fullCss = Path.GetFullPath(cssFile);
                    if (stylesheetSet.Add(fullCss))
                        stylesheets.Add(fullCss);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        var companions = new List<string>();
        foreach (var file in nonDictionaries)
        {
            var fullFile = Path.GetFullPath(file);
            if (!stylesheetSet.Contains(fullFile))
                companions.Add(file);
        }

        return new DictionaryImportDiscoveryResult(dictionaries, stylesheets, companions);
    }
}
