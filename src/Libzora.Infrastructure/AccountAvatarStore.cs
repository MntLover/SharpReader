using System.Text.Json;
using System.Text.Json.Serialization;
using Libzora.Core;

namespace Libzora.Infrastructure;

internal sealed class PersistedAccountAvatars
{
    public Dictionary<string, string>? Avatars { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(PersistedAccountAvatars))]
internal partial class AccountAvatarStorageJsonContext : JsonSerializerContext;

/// <summary>
/// Persists locally selected account avatars per user ID within each isolated
/// region directory. Selections remain strictly on this device.
/// </summary>
public sealed class AccountAvatarStore
{
    private readonly AppPaths _installationPaths;

    public AccountAvatarStore(AppPaths installationPaths)
    {
        ArgumentNullException.ThrowIfNull(installationPaths);
        _installationPaths = installationPaths;
    }

    public string GetSettingsPath(AccountRegion region)
    {
        if (!Enum.IsDefined(region))
            throw new ArgumentOutOfRangeException(nameof(region));
        var regionalPaths = AccountRegionPaths.ForRegion(_installationPaths, region);
        return Path.Combine(regionalPaths.Data, "account-avatars.json");
    }

    public async Task<string?> LoadAvatarIdAsync(AccountRegion region, Guid userId, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(region) || userId == Guid.Empty) return null;
        var settingsPath = GetSettingsPath(region);
        if (!File.Exists(settingsPath)) return null;

        var map = await ReadMapAsync(settingsPath, cancellationToken);
        return map.TryGetValue(userId.ToString("N"), out var avatarId) && !string.IsNullOrWhiteSpace(avatarId)
            ? avatarId
            : null;
    }

    public async Task SaveAvatarIdAsync(AccountRegion region, Guid userId, string? avatarId, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(region) || userId == Guid.Empty) return;

        var regionalPaths = AccountRegionPaths.ForRegion(_installationPaths, region);
        var settingsPath = Path.Combine(regionalPaths.Data, "account-avatars.json");
        DataRootMigrationState.ThrowIfActive(regionalPaths);
        if (string.IsNullOrWhiteSpace(avatarId) && !File.Exists(settingsPath)) return;
        regionalPaths.EnsureDirectories();

        using var lease = await SettingsWriteLock.AcquireAsync(regionalPaths, cancellationToken);
        var map = File.Exists(settingsPath)
            ? await ReadMapAsync(settingsPath, cancellationToken)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var key = userId.ToString("N");
        if (string.IsNullOrWhiteSpace(avatarId))
            map.Remove(key);
        else
            map[key] = avatarId.Trim().ToLowerInvariant();

        var temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var payload = new PersistedAccountAvatars
            {
                Avatars = new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase)
            };
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(output, payload, AccountAvatarStorageJsonContext.Default.PersistedAccountAvatars, cancellationToken);
            }
            SettingsFile.Publish(temporary, settingsPath);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static async Task<Dictionary<string, string>> ReadMapAsync(string settingsPath, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        PersistedAccountAvatars? persisted;
        try
        {
            await using var input = new FileStream(settingsPath, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, true);
            persisted = await JsonSerializer.DeserializeAsync(input, AccountAvatarStorageJsonContext.Default.PersistedAccountAvatars, cancellationToken);
        }
        catch (JsonException) { return result; }
        catch (IOException) { return result; }
        catch (UnauthorizedAccessException) { return result; }

        if (persisted?.Avatars is null) return result;
        foreach (var entry in persisted.Avatars)
        {
            if (!Guid.TryParse(entry.Key, out var parsedId) || parsedId == Guid.Empty) continue;
            if (string.IsNullOrWhiteSpace(entry.Value)) continue;
            result[parsedId.ToString("N")] = entry.Value.Trim().ToLowerInvariant();
        }
        return result;
    }
}
