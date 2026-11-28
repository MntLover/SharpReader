using Avalonia.Controls;
using Avalonia.VisualTree;
using Libzora.Core;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task DictionaryEntryViewUsesOriginalStyleWithoutStyleSwitcherBar() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Call("ShowStage3Page", scope.Get<Grid>("SettingsPage"), null);
        scope.Get<StackPanel>("SettingsReadingSection").IsVisible = true;
        scope.Get<Expander>("SettingsLocalResourcesExpander").IsExpanded = true;
        await Render();

        var entryView = scope.Get<DictionaryEntryView>("SettingsDictionaryEntries");
        entryView.SetEntries([new DictionaryEntry("about", "即将做某事", "LDOCE6EC v4.0")]);
        await Render();

        Assert.True(entryView.IsVisible);
        Assert.DoesNotContain(entryView.GetVisualDescendants().OfType<Button>(), _ => true);
        Assert.DoesNotContain(
            entryView.GetVisualDescendants().OfType<TextBlock>(),
            tb => tb.Text is "词条样式" or "内置样式" or "词典原样式");
        Assert.Contains(
            entryView.GetVisualDescendants().OfType<TextBlock>(),
            tb => tb.Text is not null && tb.Text.Contains("LDOCE6EC v4.0", StringComparison.Ordinal));
    });
}
