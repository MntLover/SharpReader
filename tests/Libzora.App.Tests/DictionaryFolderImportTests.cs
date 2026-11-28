using Avalonia.Controls;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    private static readonly HashSet<string> TestDictionaryExtensions =
        new([".mdx", ".azw", ".mobi", ".prc", ".txt", ".tsv", ".csv"], StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void DictionaryImportDiscoveryListsDictionariesStylesheetsAndSkippedCompanions()
    {
        var root = Path.Combine(Path.GetTempPath(), "libzora-dict-discovery-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "LDOCE6EC v4.0");
        Directory.CreateDirectory(folder);
        try
        {
            var mdx = Path.Combine(folder, "LDOCE6EC v4.0.mdx");
            var mdd = Path.Combine(folder, "LDOCE6EC v4.0.mdd");
            var css = Path.Combine(folder, "lm6.css");
            var js = Path.Combine(folder, "lm6.js");
            var jpg = Path.Combine(folder, "LDOCE6EC v4.0.jpg");
            var dsStore = Path.Combine(folder, ".DS_Store");
            File.WriteAllText(mdx, "stub");
            File.WriteAllText(mdd, "stub");
            File.WriteAllText(css, ".entry{}");
            File.WriteAllText(js, "// stub");
            File.WriteAllText(jpg, "stub");
            File.WriteAllText(dsStore, "stub");

            var discovery = DictionaryImportDiscovery.Inspect([folder], TestDictionaryExtensions);

            Assert.Equal([Path.GetFullPath(mdx)], discovery.DictionaryFiles);
            Assert.Equal([Path.GetFullPath(css)], discovery.StylesheetFiles);
            Assert.Equal(3, discovery.CompanionFiles.Count);
            Assert.DoesNotContain(discovery.CompanionFiles, file => Path.GetFileName(file) == ".DS_Store");

            var summary = discovery.BuildConfirmationMessage((text, args) =>
                args.Length == 0 ? text : string.Format(text, args));
            Assert.Contains("LDOCE6EC v4.0.mdx (MDX)", summary);
            Assert.Contains("lm6.css", summary);
            Assert.Contains("共 3 个", summary);
            Assert.Contains("是否确认导入？", summary);

            // Picking the single .mdx file directly also surfaces the sibling .css stylesheet.
            var singleFileDiscovery = DictionaryImportDiscovery.Inspect([mdx], TestDictionaryExtensions);
            Assert.Equal([Path.GetFullPath(mdx)], singleFileDiscovery.DictionaryFiles);
            Assert.Equal([Path.GetFullPath(css)], singleFileDiscovery.StylesheetFiles);
            Assert.Empty(singleFileDiscovery.CompanionFiles);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public Task ConfirmAndImportLocalDictionariesRespectsCancellationAndImportsOnConfirm() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var folder = Path.Combine(scope.Paths.ReaderCache, "dict-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var txtDict = Path.Combine(folder, "SampleWords.txt");
        File.WriteAllText(txtDict, "apple\t苹果\nbook\t书籍\n", System.Text.Encoding.UTF8);

        scope.Call("ShowStage3Page", scope.Get<Grid>("SettingsPage"), null);

        // 1. User sees discovery summary and cancels
        var cancelTask = scope.Call<Task>("ConfirmAndImportLocalDictionariesAsync", (IEnumerable<string>)[folder]);
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        var confirmMessage = scope.Get<TextBlock>("ConfirmationMessageText").Text;
        Assert.Contains("SampleWords.txt (TXT)", confirmMessage);
        scope.Get<Button>("ConfirmationCancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await cancelTask;

        Assert.Empty(scope.Window.ManagedDictionaries);
        Assert.Equal("已取消词典导入。", scope.Get<TextBlock>("DictionaryResultText").Text);

        // 2. User confirms and dictionary is imported
        var importTask = scope.Call<Task>("ConfirmAndImportLocalDictionariesAsync", (IEnumerable<string>)[folder]);
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Get<Control>("MessageOverlay").IsVisible);
        scope.Get<Button>("MessageOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await importTask;

        var imported = Assert.Single(scope.Window.ManagedDictionaries);
        Assert.Equal("SampleWords", imported.Name);
        Assert.Equal(2, imported.EntryCount);
    });
}
