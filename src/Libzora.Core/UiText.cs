using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Libzora.Core;

/// <summary>
/// Small UI-localization boundary shared by the core presentation models and
/// the Avalonia application. The core project does not know about Avalonia
/// resources; the app supplies the resource resolver during startup.
/// </summary>
public static class UiText
{
    public const string SimplifiedChinese = "zh-CN";
    public const string TraditionalChinese = "zh-Hant";
    public const string English = "en-US";
    public const string Japanese = "ja-JP";
    public const string German = "de-DE";
    public const string French = "fr-FR";
    public const string Korean = "ko-KR";
    public const string Spanish = "es-ES";
    public const string Italian = "it-IT";
    public const string Portuguese = "pt-BR";

    public static readonly IReadOnlyList<string> SupportedLanguages =
    [
        SimplifiedChinese, TraditionalChinese, English, Japanese, German,
        French, Korean, Spanish, Italian, Portuguese
    ];

    private static Func<string, string?>? _resolver;
    private static CultureInfo _culture = CultureInfo.GetCultureInfo(DetectSystemLanguage());

    public static string CurrentLanguage { get; private set; } = DetectSystemLanguage();

    public static CultureInfo CurrentCulture => _culture;

    public static bool IsEnglish => CurrentLanguage.Equals(English, StringComparison.Ordinal);

    public static bool IsChinese => CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    /// <summary>Languages that read CJK glyphs and expect CJK line-breaking rules.</summary>
    public static bool IsCjk =>
        CurrentLanguage is SimplifiedChinese or TraditionalChinese or Japanese or Korean;

    public static event EventHandler? LanguageChanged;

    /// <summary>
    /// Returns the closest supported UI language for the current operating
    /// system. Every shipped language is matched by its script or region;
    /// unsupported systems fall back to English.
    /// </summary>
    public static string DetectSystemLanguage()
    {
        var cultures = new[] { CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture };
        foreach (var culture in cultures)
            if (MatchSupportedLanguage(culture.Name) is { } language)
                return language;
        return English;
    }

    private static string? MatchSupportedLanguage(string? language)
    {
        var code = language?.Trim().Replace('_', '-');
        if (string.IsNullOrEmpty(code)) return null;
        if (code.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("zh-Hant-", StringComparison.OrdinalIgnoreCase)
            || code.Equals("zh-TW", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("zh-TW-", StringComparison.OrdinalIgnoreCase)
            || code.Equals("zh-HK", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("zh-HK-", StringComparison.OrdinalIgnoreCase)
            || code.Equals("zh-MO", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("zh-MO-", StringComparison.OrdinalIgnoreCase))
            return TraditionalChinese;
        if (code.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return SimplifiedChinese;
        if (code.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return English;
        if (code.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return Japanese;
        if (code.StartsWith("de", StringComparison.OrdinalIgnoreCase)) return German;
        if (code.StartsWith("fr", StringComparison.OrdinalIgnoreCase)) return French;
        if (code.StartsWith("ko", StringComparison.OrdinalIgnoreCase)) return Korean;
        if (code.StartsWith("es", StringComparison.OrdinalIgnoreCase)) return Spanish;
        if (code.StartsWith("it", StringComparison.OrdinalIgnoreCase)) return Italian;
        if (code.StartsWith("pt", StringComparison.OrdinalIgnoreCase)) return Portuguese;
        return null;
    }

    public static void Configure(Func<string, string?> resolver, string? language = null, bool normalize = true)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
        SetLanguage(language ?? DetectSystemLanguage(), normalize);
    }

    public static string NormalizeLanguage(string? language)
    {
        var normalized = language?.Trim();
        if (string.IsNullOrEmpty(normalized)) return DetectSystemLanguage();
        return MatchSupportedLanguage(normalized) ?? DetectSystemLanguage();
    }

    public static void SetLanguage(string? language, bool normalize = true)
    {
        var resolved = normalize
            ? NormalizeLanguage(language)
            : (string.IsNullOrWhiteSpace(language) ? DetectSystemLanguage() : language.Trim());
        var changed = !string.Equals(CurrentLanguage, resolved, StringComparison.Ordinal);
        CurrentLanguage = resolved;
        _culture = CultureInfo.GetCultureInfo(resolved);
        if (changed)
            LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Resolves a Chinese source template through the active resource set.
    /// Keeping the source as the fallback makes old settings and unit tests
    /// safe even before the Avalonia resource resolver has been configured.
    /// </summary>
    public static string Get(string source, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(source);
        var translated = _resolver?.Invoke(source);
        var text = string.IsNullOrWhiteSpace(translated) ? source : translated;
        if (args.Length == 0) return text;

        try
        {
            return string.Format(CurrentCulture, text, args);
        }
        catch (FormatException)
        {
            // A malformed external translation must not break an operation or
            // hide the original status text.
            return text;
        }
    }

    /// <summary>
    /// Translates an already-composed UI string when it is present as an exact
    /// resource entry. This is useful at UI boundaries for messages produced
    /// by lower-level services; templated messages should use <see cref="Get"/>
    /// at the call site instead.
    /// </summary>
    public static string Localize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var translated = _resolver?.Invoke(value);
        return string.IsNullOrWhiteSpace(translated) ? value : translated;
    }

    /// <summary>
    /// Stable resource key for a source string. Hash keys keep XAML markup
    /// compact even for long explanatory sentences and avoid punctuation
    /// escaping problems in Avalonia markup extensions.
    /// </summary>
    public static string ResourceKey(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(source));
        return $"Ui.Auto.{Convert.ToHexString(hash)[..16]}";
    }
}
