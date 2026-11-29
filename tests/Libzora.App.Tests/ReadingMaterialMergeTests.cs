using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReadingMaterialMergedCardKeepsBothSourcesAndSelectsBothRecords(bool bookmark) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (local, device) = await LoadMergeCardAsync(scope, bookmark);
        var merged = Assert.Single(scope.Window.ReadingMaterials);
        Assert.True(merged.IsMerged);
        Assert.True(merged.HasLocalSource && merged.HasDeviceSource);
        var group = Assert.Single(scope.Window.ReadingMaterialGroups);
        Assert.True(group.IsMixedSource);
        Assert.Contains("Kindle Scribe", group.SourceLabel);
        Assert.Equal("本地 1 条 · 设备 1 条 · 当前显示 1 条", scope.Get<TextBlock>("ReadingMaterialsSummaryText").Text);
        group.IsExpanded = true;
        await Render();
        var card = ReadingMaterialCard(scope, merged);
        var badges = card.GetVisualDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("readingMaterialSourceBadge") && border.IsVisible).ToArray();
        Assert.Equal(2, badges.Length);
        Assert.Equal("本地", Assert.IsType<TextBlock>(badges[0].Child).Text);
        Assert.Equal("Kindle Scribe", Assert.IsType<TextBlock>(badges[1].Child).Text);
        Assert.NotEqual(Assert.IsAssignableFrom<ISolidColorBrush>(badges[0].Background).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(badges[1].Background).Color);
        var point = card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), scope.Window)!.Value;
        scope.Window.MouseDown(point, MouseButton.Left);
        scope.Window.MouseUp(point, MouseButton.Left);
        await Render();
        Assert.True(local.IsSelected && device.IsSelected && merged.IsSelected);
        Assert.True(scope.Get<Button>("ReadingMaterialsLocateButton").IsEnabled);
        Assert.False(scope.Get<Button>("DeleteReadingMaterialsButton").IsEnabled); // The device row remains read-only.
        Assert.Equal(2, merged.SourceItems.Count);
        Assert.All(merged.SourceItems, item => Assert.False(string.IsNullOrWhiteSpace(item.ToRecord().SourceLabel)));
        Capture(scope.Window, bookmark ? "notes-merged-bookmark" : "notes-merged-highlight");
        scope.Call("SetReadingMaterialsExportMode", true);
        Assert.All(Assert.Single(scope.Window.ReadingMaterials).SourceItems, item => Assert.True(item.IsSelected));
        Assert.True(scope.Get<Button>("ExportReadingMaterialsTextButton").IsEnabled);
    });

    [Fact]
    public Task ReadingMaterialSourceFiltersAndMergePreferencePreserveUnderlyingRows() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (local, device) = await LoadMergeCardAsync(scope, false);
        var filter = scope.Get<ComboBox>("ReadingMaterialsSourceBox");
        filter.SelectedIndex = 1;
        Assert.Same(local, Assert.Single(scope.Window.ReadingMaterials));
        filter.SelectedIndex = 2;
        Assert.Same(device, Assert.Single(scope.Window.ReadingMaterials));
        filter.SelectedIndex = 0;
        Assert.True(Assert.Single(scope.Window.ReadingMaterials).IsMerged);
        scope.Get<ToggleSwitch>("ReadingMaterialsMergeSourcesCheck").IsChecked = false;
        Assert.True(await scope.Call<Task<bool>>("FlushAppSettingsAsync"));
        Assert.Equal(2, scope.Window.ReadingMaterials.Count);
        Assert.False((await new AppSettingsStore(scope.Paths).LoadAsync()).ReadingMaterialsMergeSources);
        scope.Get<ToggleSwitch>("ReadingMaterialsMergeSourcesCheck").IsChecked = true;
        Assert.True(await scope.Call<Task<bool>>("FlushAppSettingsAsync"));
        Assert.True(Assert.Single(scope.Window.ReadingMaterials).IsMerged);
        Assert.Equal(2, scope.Field<List<Stage3ReadingMaterialViewModel>>("_allStage3ReadingMaterials").Count);
    });

    [Fact]
    public Task ReadingMaterialMergedCardFallsBackToLocalOnceOnDisconnect() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var (local, _) = await LoadMergeCardAsync(scope, false);
        var merged = Assert.Single(scope.Window.ReadingMaterials);
        merged.IsSelected = true;
        scope.Call("SetDisconnectedDeviceUi", (object?)null);
        Assert.Same(local, Assert.Single(scope.Window.ReadingMaterials));
        Assert.True(local.IsSelected);
        var group = Assert.Single(scope.Window.ReadingMaterialGroups);
        scope.Call("SetDisconnectedDeviceUi", (object?)null);
        Assert.Same(group, Assert.Single(scope.Window.ReadingMaterialGroups));
        Assert.True(scope.Get<Button>("DeleteReadingMaterialsButton").IsEnabled);
    });

    [Fact]
    public Task ReadingMaterialFailureCopyIsNotRenderedAsQuotedBookText() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var clip = new KindleClipping
        {
            Type = KindleClippingType.Highlight, TextResolutionFailure = KindleClippingTextFailure.MissingEdition,
            Content = "未找到该批注对应版本的书籍", IsTextResolved = false
        };
        using var item = new Stage3ReadingMaterialViewModel(ReadingMaterialSource.Device, "Book", "划线", "", "", clip.Content,
            "", DateTimeOffset.UtcNow, null, clip);
        Assert.Equal("未找到该批注对应版本的书籍", item.QuoteLabel);
        ((Libzora.App)Application.Current!).ApplyLanguage("en-US");
        Assert.Equal("The book edition for this annotation was not found on the device", item.QuoteLabel);
        ((Libzora.App)Application.Current!).ApplyLanguage("zh-CN");
    });

    [Fact]
    public Task ReadingMaterialPageHasNoExperimentalWarning() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        await LoadMergeCardAsync(scope, false);
        Assert.Null(scope.Window.FindControl<Border>("KindleAnnotationExperimentalNotice"));
        Assert.DoesNotContain(scope.Get<Grid>("ReadingMaterialsPage").GetVisualDescendants().OfType<TextBlock>(),
            block => block.Text?.Contains("实验性", StringComparison.Ordinal) == true);
    });

    private static async Task<(Stage3ReadingMaterialViewModel Local, Stage3ReadingMaterialViewModel Device)> LoadMergeCardAsync(TestWindow scope, bool bookmark)
    {
        await LoadDisconnectNotesAsync(scope, includeDeviceNotes: false);
        var annotation = Assert.Single(scope.Window.ReadingMaterials).LocalAnnotation!;
        ReaderBookmark? localBookmark = bookmark ? new ReaderBookmark
        {
            BookId = annotation.BookId, BookFileId = annotation.BookFileId, Quote = "anybody else whom I knew as well",
            ChapterPath = annotation.ChapterPath, Title = "Economy"
        } : null;
        var local = new Stage3ReadingMaterialViewModel(ReadingMaterialSource.Local, "Walden", bookmark ? "书签" : "划线", "Economy", "local-position",
            bookmark ? localBookmark!.Quote : "I would fain say something, not so much concerning the Chinese and Sandwich Islanders.", "", DateTimeOffset.UtcNow,
            bookmark ? null : annotation, null, localBookmark: localBookmark);
        var clip = new KindleClipping { Id = "kindle-db:Walden:shared-record", Type = bookmark ? KindleClippingType.Bookmark : KindleClippingType.Highlight,
            Content = bookmark ? "书签" : local.Quote, BookTitle = "Walden", IsReadOnly = true };
        var device = new Stage3ReadingMaterialViewModel(ReadingMaterialSource.Device, "Walden", local.TypeLabel, "位置 1187", "位置 1187", clip.Content, "",
            local.UpdatedAt, null, clip, sourceDeviceId: "DISCONNECT-HOVER", sourceDeviceName: "Kindle Scribe", canDeleteDeviceNotes: false);
        var all = scope.Field<List<Stage3ReadingMaterialViewModel>>("_allStage3ReadingMaterials");
        foreach (var item in all) item.Dispose();
        all.Clear();
        all.AddRange([local, device]);
        scope.Set("_readingMaterialMatches", new[] { new KindleReadingMaterialMatch(annotation.BookId,
            localBookmark?.Id ?? annotation.Id, clip.Type, clip.Id) });
        scope.Call("ApplyReadingMaterialsFilter");
        return (local, device);
    }
}
