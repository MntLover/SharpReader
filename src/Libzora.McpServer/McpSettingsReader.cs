using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.McpServer;

/// <summary>Reads the current permission snapshot without enabling defaults on errors.</summary>
internal sealed class McpSettingsReader(AppPaths paths, bool trackActiveRegion)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    public string SettingsPath => paths.Settings;

    public McpServerSettings? Read()
    {
        try
        {
            if (File.Exists(Path.Combine(paths.Root, ".libzora-migrated.json")) ||
                File.Exists(Path.Combine(paths.InstallationRoot, ".libzora-migrated.json")))
                return null;
            if (trackActiveRegion)
            {
                var installation = new AppPaths(paths.InstallationRoot);
                var sessionPath = Path.Combine(installation.Data, "account-session.json");
                var region = AccountRegion.International;
                if (File.Exists(sessionPath))
                {
                    using var session = new FileStream(sessionPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sessionDocument = JsonDocument.Parse(session);
                    if (sessionDocument.RootElement.ValueKind != JsonValueKind.Object ||
                        !sessionDocument.RootElement.TryGetProperty("activeRegion", out var property) ||
                        property.ValueKind != JsonValueKind.Number || !property.TryGetInt32(out var value) || !Enum.IsDefined((AccountRegion)value)) return null;
                    region = (AccountRegion)value;
                }
                var active = AccountRegionPaths.ForRegion(installation, region);
                if (!string.Equals(Path.GetFullPath(active.Root), Path.GetFullPath(paths.Root), PathComparison)) return null;
            }
            using var stream = new FileStream(paths.Settings, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.EnumerateObject().Any(property =>
                    property.Name.Equals("McpServer", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.Object))
                return null;
            var settings = document.RootElement.Deserialize<AppSettings>(JsonOptions);
            return settings?.McpServer is null ? null : McpServerSettings.Normalize(settings.McpServer);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
