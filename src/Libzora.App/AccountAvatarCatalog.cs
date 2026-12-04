using Avalonia.Media;

namespace Libzora;

internal sealed record AccountTreeAvatarDefinition(
    string Id,
    string LabelSource,
    Color Backdrop,
    Color Primary,
    Color Highlight,
    Color Trunk,
    Color Accent);

internal static class AccountAvatarCatalog
{
    internal static IReadOnlyList<AccountTreeAvatarDefinition> All { get; } =
    [
        new("pine", "松树", Color.Parse("#EAF2F0"), Color.Parse("#2E5E52"), Color.Parse("#4E8778"), Color.Parse("#4B3F37"), Color.Parse("#234A40")),
        new("camphor", "樟树", Color.Parse("#ECF3E9"), Color.Parse("#3A6B38"), Color.Parse("#6B9B5B"), Color.Parse("#5A4635"), Color.Parse("#2B522A")),
        new("maple", "枫树", Color.Parse("#F8ECE8"), Color.Parse("#B84534"), Color.Parse("#DC7B4A"), Color.Parse("#553D34"), Color.Parse("#8E2F23")),
        new("willow", "柳树", Color.Parse("#EFF4EB"), Color.Parse("#668E55"), Color.Parse("#93B874"), Color.Parse("#5B4D41"), Color.Parse("#4B6E3E")),
        new("ginkgo", "银杏", Color.Parse("#F8F2E2"), Color.Parse("#C78D1E"), Color.Parse("#E5BC4E"), Color.Parse("#5D4A38"), Color.Parse("#9E6C13")),
        new("cypress", "柏树", Color.Parse("#ECEFF4"), Color.Parse("#3D5266"), Color.Parse("#667F96"), Color.Parse("#45434C"), Color.Parse("#2B3B4B")),
        new("sakura", "樱花", Color.Parse("#F9EEF1"), Color.Parse("#C96C80"), Color.Parse("#E9A6B4"), Color.Parse("#5A4248"), Color.Parse("#A74F63")),
        new("bamboo", "竹", Color.Parse("#ECF4EE"), Color.Parse("#4B7F60"), Color.Parse("#82B390"), Color.Parse("#355B45"), Color.Parse("#2A4A38")),
        new("palm", "棕榈", Color.Parse("#F6EFE6"), Color.Parse("#3F7A68"), Color.Parse("#6EA68E"), Color.Parse("#7B583E"), Color.Parse("#C87442")),
        new("plum", "梅树", Color.Parse("#F6EEF0"), Color.Parse("#B83B4B"), Color.Parse("#E18691"), Color.Parse("#4A3D3B"), Color.Parse("#8C2735")),
        new("birch", "白桦", Color.Parse("#F1F2EA"), Color.Parse("#8B9E44"), Color.Parse("#B6C468"), Color.Parse("#F7F5F0"), Color.Parse("#3E3D3A")),
        new("baobab", "猴面包树", Color.Parse("#F5EFE7"), Color.Parse("#687A46"), Color.Parse("#91A365"), Color.Parse("#8B6448"), Color.Parse("#A97E5E"))
    ];

    private static readonly Dictionary<string, AccountTreeAvatarDefinition> ById =
        All.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);

    public static string? NormalizeId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return ById.TryGetValue(id.Trim(), out var definition) ? definition.Id : null;
    }

    public static bool TryGet(string? id, out AccountTreeAvatarDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(id) && ById.TryGetValue(id.Trim(), out var found))
        {
            definition = found;
            return true;
        }

        definition = null!;
        return false;
    }
}
