using Libzora.Infrastructure;

namespace Libzora.McpServer;

internal static class McpRootPath
{
    public static AppPaths ResolvePaths(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var configuredRoot = ReadArgument(args, "--root") ?? Environment.GetEnvironmentVariable("LIBZORA_ROOT");
        var installationRoot = ReadArgument(args, "--installation-root");
        if (!string.IsNullOrWhiteSpace(configuredRoot))
        {
            var root = Path.GetFullPath(configuredRoot.Trim());
            var resolvedInstallationRoot = string.IsNullOrWhiteSpace(installationRoot)
                ? InferInstallationRoot(root)
                : Path.GetFullPath(installationRoot.Trim());
            return new AppPaths(root, resolvedInstallationRoot);
        }

        string rootDirectory;
#if WINDOWS
        // Published server lives under the desktop app's mcp directory.
        var appDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = Path.GetFileName(appDirectory).Equals("mcp", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(appDirectory) ?? appDirectory : appDirectory;
        rootDirectory = AppRootConfiguration.ResolveRoot(parent);
#else
        if (OperatingSystem.IsMacOS())
            rootDirectory = AppRootConfiguration.ResolveRoot(
                Libzora.Platform.MacOS.MacOSAppData.PrepareConfigurationDirectory(),
                Libzora.Platform.MacOS.MacOSAppData.ResolveRoot());
        else if (OperatingSystem.IsLinux())
            rootDirectory = AppRootConfiguration.ResolveRoot(
                Libzora.Platform.Linux.LinuxAppData.ResolveConfigurationDirectory(),
                Libzora.Platform.Linux.LinuxAppData.ResolveRoot());
        else
            throw new PlatformNotSupportedException("MCP data paths are not supported on this platform.");
#endif
        var installation = new AppPaths(rootDirectory);
        return AccountRegionPaths.ForRegion(installation, AccountRegionPaths.ReadActiveRegion(installation));
    }

    private static string InferInstallationRoot(string root)
    {
        var directory = new DirectoryInfo(root);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return directory.Name.Equals("international", comparison)
            && directory.Parent is { } regions
            && regions.Name.Equals("regions", comparison)
            && regions.Parent is { } installation
                ? installation.FullName : directory.FullName;
    }

    private static string? ReadArgument(IReadOnlyList<string> args, string name)
    {
        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            if (argument.Equals(name, StringComparison.OrdinalIgnoreCase))
                return index + 1 < args.Count ? args[index + 1] : throw new ArgumentException($"{name} requires a directory path.", nameof(args));
            var prefix = name + "=";
            if (argument.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return argument[prefix.Length..];
        }
        return null;
    }
}
