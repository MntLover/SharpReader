using Avalonia.Media;

namespace Libzora;

internal sealed record AccountTreeAvatarDefinition(
    string Id,
    string LabelSource,
    Color BackdropTop,
    Color BackdropBottom,
    Color Primary,
    Color Highlight,
    Color Shadow,
    Color Trunk,
    Color TrunkLight,
    Color Accent);

internal static class AccountAvatarCatalog
{
    internal static IReadOnlyList<AccountTreeAvatarDefinition> All { get; } =
    [
        new("pine", "松树", Color.Parse("#EFF4F2"), Color.Parse("#EAEFED"), Color.Parse("#2A5B4E"), Color.Parse("#4D8A78"), Color.Parse("#1A3D34"), Color.Parse("#4C3C32"), Color.Parse("#725C4E"), Color.Parse("#74AE9B")),
        new("camphor", "樟树", Color.Parse("#EFF4EC"), Color.Parse("#EAEFE7"), Color.Parse("#38693B"), Color.Parse("#6DA162"), Color.Parse("#214526"), Color.Parse("#534132"), Color.Parse("#7B634E"), Color.Parse("#90BE7E")),
        new("maple", "枫树", Color.Parse("#F8F0EC"), Color.Parse("#F3EBE7"), Color.Parse("#BC422F"), Color.Parse("#E27C43"), Color.Parse("#85261C"), Color.Parse("#4A3731"), Color.Parse("#73574D"), Color.Parse("#F0A45A")),
        new("willow", "柳树", Color.Parse("#F0F5EC"), Color.Parse("#EBF0E7"), Color.Parse("#5F8E4E"), Color.Parse("#92BC72"), Color.Parse("#3D6333"), Color.Parse("#5A4C3E"), Color.Parse("#806E5B"), Color.Parse("#B4D38E")),
        new("ginkgo", "银杏", Color.Parse("#F9F3E6"), Color.Parse("#F4EEE1"), Color.Parse("#CA8F1B"), Color.Parse("#ECC34C"), Color.Parse("#94620E"), Color.Parse("#574434"), Color.Parse("#7F664F"), Color.Parse("#F6DA78")),
        new("cypress", "柏树", Color.Parse("#EEF1F5"), Color.Parse("#E9ECF0"), Color.Parse("#365165"), Color.Parse("#618096"), Color.Parse("#1F3342"), Color.Parse("#453F44"), Color.Parse("#6B636A"), Color.Parse("#87A4B6")),
        new("sakura", "樱花", Color.Parse("#F9F0F2"), Color.Parse("#F4EBED"), Color.Parse("#CC6C82"), Color.Parse("#EEB0BE"), Color.Parse("#994358"), Color.Parse("#523B41"), Color.Parse("#7A5B63"), Color.Parse("#FCE2E8")),
        new("bamboo", "竹", Color.Parse("#EEF4EF"), Color.Parse("#E9EFEA"), Color.Parse("#467E5C"), Color.Parse("#7CB38C"), Color.Parse("#28523A"), Color.Parse("#366348"), Color.Parse("#699B78"), Color.Parse("#22402E")),
        new("palm", "棕榈", Color.Parse("#F7F1E8"), Color.Parse("#F2ECE3"), Color.Parse("#3A7963"), Color.Parse("#6BA88B"), Color.Parse("#225142"), Color.Parse("#7A563C"), Color.Parse("#A2795A"), Color.Parse("#C76F3C")),
        new("plum", "梅树", Color.Parse("#F7EFF1"), Color.Parse("#F2EAEC"), Color.Parse("#BC3548"), Color.Parse("#E88A97"), Color.Parse("#851D2C"), Color.Parse("#3D3233"), Color.Parse("#655556"), Color.Parse("#F5CF86")),
        new("birch", "白桦", Color.Parse("#F2F3EB"), Color.Parse("#EDEEE6"), Color.Parse("#859C3F"), Color.Parse("#B5C766"), Color.Parse("#5B7129"), Color.Parse("#F4F2EC"), Color.Parse("#FFFFFF"), Color.Parse("#3A3936")),
        new("baobab", "猴面包树", Color.Parse("#F6F0E8"), Color.Parse("#F1EBE3"), Color.Parse("#647843"), Color.Parse("#92A663"), Color.Parse("#42522A"), Color.Parse("#855D42"), Color.Parse("#AE8464"), Color.Parse("#5E3E2A"))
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
