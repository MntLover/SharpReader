namespace Libzora.Infrastructure;

public sealed record StorageCategoryUsage(string Key, long Bytes, int FileCount);

public sealed record StorageUsageSnapshot(
    IReadOnlyList<StorageCategoryUsage> Categories,
    long ClearableCacheBytes,
    bool IsIncomplete)
{
    public long TotalBytes => Categories.Sum(category => category.Bytes);
}

/// <summary>Measures the active region's data without traversing links or installation files.</summary>
public sealed class StorageUsageService(AppPaths paths)
{
    private static readonly string[] Keys = ["books", "dictionaries", "fonts", "cache", "backupsTrash", "other"];
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public StorageUsageSnapshot Measure(CancellationToken cancellationToken = default)
    {
        var totals = Keys.ToDictionary(key => key, _ => (Bytes: 0L, Files: 0));
        long clearable = 0;
        var incomplete = false;

        Scan(paths.Data, file =>
        {
            var relative = Path.GetRelativePath(paths.Data, file.FullName);
            var part = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            var key = part switch
            {
                "library" => "books",
                "dictionaries" => "dictionaries",
                "fonts" => "fonts",
                "reader-cache" or "logs" or "covers" or "reading-material-covers" => "cache",
                "trash" => "backupsTrash",
                _ => "other"
            };
            Add(key, file);
            if ((IsUnder(file.FullName, paths.ReaderCache)
                 && !IsUnder(file.FullName, Path.Combine(paths.ReaderCache, "import-staging")))
                || IsUnder(file.FullName, paths.Logs))
                clearable += file.Length;
        }, () => incomplete = true, cancellationToken);

        Scan(paths.Backups, file => Add("backupsTrash", file), () => incomplete = true, cancellationToken);
        foreach (var directory in new[] { paths.BrowserData, paths.Plugins, paths.PluginData })
            Scan(directory, file => Add("other", file), () => incomplete = true, cancellationToken);

        return new StorageUsageSnapshot(
            Keys.Select(key => new StorageCategoryUsage(key, totals[key].Bytes, totals[key].Files)).ToArray(),
            clearable, incomplete);

        void Add(string key, FileInfo file)
        {
            var current = totals[key];
            totals[key] = (current.Bytes + file.Length, current.Files + 1);
        }
    }

    /// <summary>Deletes only reader cache and logs; active import staging and links are preserved.</summary>
    public bool ClearCache(CancellationToken cancellationToken = default)
    {
        // A junction at either parent would redirect deletion outside the active data tree.
        try
        {
            if ((Directory.Exists(paths.Root) && (File.GetAttributes(paths.Root) & FileAttributes.ReparsePoint) != 0)
                || (Directory.Exists(paths.Data) && (File.GetAttributes(paths.Data) & FileAttributes.ReparsePoint) != 0))
                return false;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        var incomplete = false;
        foreach (var directory in new[] { paths.ReaderCache, paths.Logs })
        {
            Scan(directory, file =>
            {
                if (IsUnder(file.FullName, Path.Combine(paths.ReaderCache, "import-staging"))) return;
                try { file.Delete(); }
                catch (IOException) { incomplete = true; }
                catch (UnauthorizedAccessException) { incomplete = true; }
            }, () => incomplete = true, cancellationToken);
        }
        return !incomplete;
    }

    private static bool IsUnder(string path, string root) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, PathComparison);

    private static void Scan(string root, Action<FileInfo> visit, Action onError, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Directory.Exists(root)) return;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) { onError(); continue; }
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) { onError(); continue; }
                        if ((attributes & FileAttributes.Directory) != 0) pending.Push(path);
                        else visit(new FileInfo(path));
                    }
                    catch (IOException) { onError(); }
                    catch (UnauthorizedAccessException) { onError(); }
                }
            }
            catch (IOException) { onError(); }
            catch (UnauthorizedAccessException) { onError(); }
        }
    }
}
