using System.Collections.Frozen;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Loads the language resource dictionary used by DynamicResource bindings and
/// connects it to the culture-neutral UiText facade used by code-behind and
/// presentation models.
/// </summary>
public sealed class UiLanguageService
{
    private const string ResourcePrefix = "avares://Libzora.App/Resources/Strings.";
    private const string CatalogProbeSource = "返回书库";
    private readonly Application _application;
    private FrozenDictionary<string, string> _translationCatalog =
        new Dictionary<string, string>(StringComparer.Ordinal).ToFrozenDictionary(StringComparer.Ordinal);

    public UiLanguageService(Application application)
    {
        _application = application;
        UiText.Configure(Resolve, UiText.CurrentLanguage);
        Apply(UiText.CurrentLanguage);
    }

    public void Apply(string? language)
    {
        var normalized = UiText.NormalizeLanguage(language);
        var dictionaries = _application.Resources.MergedDictionaries;
        var oldLanguageDictionary = dictionaries
            .OfType<ResourceInclude>()
            .FirstOrDefault(include =>
                include.Source?.ToString()?.Contains("/Resources/Strings.", StringComparison.Ordinal) == true);

        if (oldLanguageDictionary is not null)
            dictionaries.Remove(oldLanguageDictionary);

        var languageDictionary = new ResourceInclude(new Uri($"{ResourcePrefix}{normalized}.axaml"))
        {
            Source = new Uri($"{ResourcePrefix}{normalized}.axaml")
        };
        dictionaries.Insert(0, languageDictionary);

        // ResourceInclude loads lazily. Resolve one stable automatic string on
        // the UI thread, then snapshot the string resources for thread-safe use
        // by infrastructure and background tasks.
        var probeKey = UiText.ResourceKey(CatalogProbeSource);
        if (!languageDictionary.TryGetResource(probeKey, _application.ActualThemeVariant, out _))
            throw new InvalidOperationException($"The UI language catalog is missing its probe resource: {normalized}");

        var catalog = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in languageDictionary.Loaded!)
            if (key is string resourceKey && value is string text)
                catalog[resourceKey] = text;
        Volatile.Write(ref _translationCatalog, catalog.ToFrozenDictionary(StringComparer.Ordinal));
        UiText.SetLanguage(normalized);
    }

    private string? Resolve(string source)
    {
        var key = UiText.ResourceKey(source);
        var catalog = Volatile.Read(ref _translationCatalog);
        return catalog.TryGetValue(key, out var translated) ? translated : null;
    }
}
