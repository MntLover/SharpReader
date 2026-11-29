using Libzora.Core;
using Xunit;

namespace Libzora.Tests;

public sealed class UiTextLanguageTests
{
    [Theory]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh-HK", "zh-Hant")]
    [InlineData("zh-Hant", "zh-Hant")]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("zh-Hans", "zh-CN")]
    [InlineData("en-GB", "en-US")]
    [InlineData("de", "de-DE")]
    [InlineData("fr-CA", "fr-FR")]
    [InlineData("pt", "pt-BR")]
    [InlineData("ja", "ja-JP")]
    [InlineData("ko-KR", "ko-KR")]
    [InlineData("es-419", "es-ES")]
    [InlineData("it-IT", "it-IT")]
    public void NormalizesEveryShippedLanguage(string input, string expected)
    {
        Assert.Equal(expected, UiText.NormalizeLanguage(input));
    }

    [Fact]
    public void UnsupportedSystemLanguageFallsBackToAShippedLanguage()
    {
        Assert.Contains(UiText.NormalizeLanguage("ru-RU"), UiText.SupportedLanguages);
    }

    [Fact]
    public void ShipsTenInterfaceLanguages()
    {
        Assert.Equal(10, UiText.SupportedLanguages.Count);
        Assert.Equal(10, UiText.SupportedLanguages.Distinct(StringComparer.Ordinal).Count());
    }
}
