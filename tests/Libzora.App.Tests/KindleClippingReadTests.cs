using System.Reflection;
using Avalonia.Controls;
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
    public Task KindleDatabaseBookmarkWithInternalTitleSuffixSharesLocalBookGroup(bool truncated) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var scenario = await LoadAnnotationScenarioAsync(scope);
        await scope.Field<ReaderDataService>("_readerData").SaveBookmarkAsync(new ReaderBookmark
        {
            BookId = scenario.Book.Id, BookFileId = scenario.File.Id, ChapterPath = "chapter.xhtml",
            Title = "Local bookmark"
        });
        var bookTitle = scenario.Book.Title;
        if (truncated)
        {
            bookTitle = "Walden, and On The Duty Of Civil Disobedience";
            await scope.Field<IBookLibraryService>("_library").RenameBookAsync(scenario.Book.Id, bookTitle);
            Assert.Single(scope.Window.DeviceBooks).Book.Title = bookTitle;
        }
        var fallback = (truncated ? bookTitle[..31] : bookTitle) + ":00D8DD9F";
        var databaseBookmark = new KindleClipping
        {
            Id = "kindle-db:fixture:bookmark", BookTitle = fallback, Type = KindleClippingType.Bookmark,
            IsReadOnly = true, SourceBook = new("fixture", null, fallback), Content = "书签"
        };
        scenario.Service.NotesReader = _ => Task.FromResult<IReadOnlyList<KindleClipping>>([databaseBookmark, new()
        {
            Id = "txt-bookmark", BookTitle = fallback, Type = KindleClippingType.Bookmark, Content = "书签"
        }, new()
        {
            Id = "kindle-db:unknown:bookmark", BookTitle = "Kkindle USB Pi Zhu Yan Zheng 2:3800FB00",
            Type = KindleClippingType.Bookmark, IsReadOnly = true,
            SourceBook = new("unknown", null, "Kkindle USB Pi Zhu Yan Zheng 2:3800FB00")
        }]);
        scope.Call("RequestKindleClippingReload", scenario.Device, false);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");

        var group = Assert.Single(scope.Window.ReadingMaterialGroups, item => item.BookTitle == bookTitle);
        Assert.True(group.IsMixedSource);
        Assert.Equal(2, group.Items.Count);
        Assert.All(group.Items, item => Assert.Equal(ReadingMaterialKind.Bookmark, item.Kind));
        Assert.Same(databaseBookmark, Assert.Single(group.Items, item => item.Source == ReadingMaterialSource.Device).KindleClipping);
        Assert.Equal(fallback, databaseBookmark.BookTitle);
        Assert.Single(Assert.Single(scope.Window.ReadingMaterialGroups, item => item.BookTitle == fallback).Items);
        Assert.Single(Assert.Single(scope.Window.ReadingMaterialGroups, item => item.BookTitle == "Kkindle USB Pi Zhu Yan Zheng 2").Items);

        group.IsExpanded = true;
        await Render();
        var badges = scope.Get<Grid>("ReadingMaterialsPage").GetVisualDescendants().OfType<Border>()
            .Where(border => border.IsVisible && border.Classes.Contains("readingMaterialSourceBadge")
                && border.DataContext is Stage3ReadingMaterialViewModel item && group.Items.Contains(item))
            .ToArray();
        Assert.Equal(2, badges.Length);
        foreach (var badge in badges)
        {
            var item = Assert.IsType<Stage3ReadingMaterialViewModel>(badge.DataContext);
            var text = Assert.IsType<TextBlock>(badge.Child);
            Assert.Equal(item.SourceLabel, text.Text);
            var resourcePrefix = item.Source == ReadingMaterialSource.Local
                ? "ReadingMaterialLocal" : "ReadingMaterialDevice";
            Assert.Equal(((ISolidColorBrush)AppAppearanceResources.GetBrush(resourcePrefix + "FillBrush")).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(badge.Background).Color);
            Assert.Equal(((ISolidColorBrush)AppAppearanceResources.GetBrush(resourcePrefix + "InkBrush")).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
        }
    });

    [Fact]
    public Task KindleClippingConcurrentPageLoadsShareOneDeviceRead() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var s = await LoadAnnotationScenarioAsync(scope);
        var before = s.Service.NotesRequests;
        var release = new TaskCompletionSource<IReadOnlyList<KindleClipping>>();
        s.Service.NotesReader = token => release.Task.WaitAsync(token);
        scope.Call("RequestKindleClippingReload", s.Device, false);
        var first = scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Until(() => s.Service.NotesRequests > before);
        var second = scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Same(first, second);
        release.SetResult(s.Service.Notes);
        await Task.WhenAll(first, second);
        Assert.Equal(before + 1, s.Service.NotesRequests);
        Assert.Single(scope.Window.ReadingMaterials);
    });

    [Fact]
    public Task KindleClippingReloadKeepsExactVersionTextButRereadsChangedEdition() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var s = await LoadAnnotationScenarioAsync(scope);
        var book = Assert.Single(scope.Window.DeviceBooks).Book;
        book.ModifiedAt = DateTimeOffset.UtcNow.AddDays(-1);
        book.Size = 1234;
        var record = Assert.Single(s.Service.AnnotationSnapshot!.Records);
        s.Service.NotesReader = _ => Task.FromResult<IReadOnlyList<KindleClipping>>([new()
        {
            Id = "kindle-db:" + record.AnnotationId, BookTitle = book.Title,
            Type = KindleClippingType.Highlight, SourceBook = record.Book,
            StartPosition = record.Start, EndPosition = record.End, IsReadOnly = true,
            Content = "划线原文待定位"
        }]);
        var before = s.Service.ExportRequests;
        scope.Call("RequestKindleClippingReload", s.Device, false);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Equal(before + 1, s.Service.ExportRequests);
        var saved = Assert.Single((await new KindleDeviceAuxiliaryCacheStore(scope.Paths).GetAsync(s.Device.Identity))!.Clippings);
        Assert.True(saved.IsTextResolved);
        Assert.Equal("你好，世界。😀", saved.Content);
        Assert.NotNull(saved.TextResolutionStamp);

        scope.Call("RequestKindleClippingReload", s.Device, true);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Equal(before + 1, s.Service.ExportRequests);
        var tasks = AnnotationTasks(scope);
        Assert.Single(tasks.GetSnapshot(), task => task.Title == "读取 Kindle 划线原文");

        book.ModifiedAt = book.ModifiedAt.Value.AddMinutes(1);
        scope.Call("RequestKindleClippingReload", s.Device, false);
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Equal(before + 2, s.Service.ExportRequests);
    });

    [Fact]
    public Task KindleClippingMutationDuringActiveLoadQueuesOneFreshReload() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var s = await LoadAnnotationScenarioAsync(scope);
        var before = s.Service.NotesRequests;
        var release = new TaskCompletionSource<IReadOnlyList<KindleClipping>>();
        s.Service.NotesReader = token => s.Service.NotesRequests == before + 1
            ? release.Task.WaitAsync(token) : Task.FromResult(s.Service.Notes);
        scope.Call("RequestKindleClippingReload", s.Device, false);
        var first = scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Until(() => s.Service.NotesRequests > before);
        scope.Call("RequestKindleClippingReload", s.Device, false);
        var second = scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Same(first, second);
        release.SetResult([]);
        await first;
        Assert.Equal(before + 2, s.Service.NotesRequests);
        Assert.Single(scope.Window.ReadingMaterials);
    });

    [Fact]
    public Task KindleClippingReadWaitsForAuthoritativeShelfScan() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var s = await LoadAnnotationScenarioAsync(scope);
        var before = s.Service.NotesRequests;
        var scan = new TaskCompletionSource();
        scope.Set("_deviceBookScanTask", scan.Task);
        scope.Call("RequestKindleClippingReload", s.Device, false);
        var read = scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Until(() => scope.Field<CancellationTokenSource?>("_kindleClippingReadCancellation") is not null);
        Assert.Equal(before, s.Service.NotesRequests);
        scan.SetResult();
        await read;
        Assert.Equal(before + 1, s.Service.NotesRequests);
    });

    [Fact]
    public Task LocalAnnotationChangeDuringSharedLoadIsNotLost() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var s = await LoadAnnotationScenarioAsync(scope);
        var before = s.Service.NotesRequests;
        var release = new TaskCompletionSource<IReadOnlyList<KindleClipping>>();
        s.Service.NotesReader = token => release.Task.WaitAsync(token);
        scope.Call("RequestKindleClippingReload", s.Device, false);
        var read = scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Until(() => s.Service.NotesRequests > before);
        await scope.Field<ReaderDataService>("_readerData").SaveAnnotationAsync(new()
        {
            BookId = s.Book.Id, BookFileId = s.File.Id, ChapterPath = "Text/chapter.xhtml",
            StartOffset = 0, EndOffset = 4, SelectedText = "新批注",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        scope.Call("MarkReadingMaterialsDirty");
        release.SetResult(s.Service.Notes);
        await read;
        Assert.Single(scope.Window.ReadingMaterials, item => item.Source == ReadingMaterialSource.Local);
    });

    [Fact]
    public Task KindleClippingDisplayTaskCanBeCanceledAndRetried() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var s = await LoadAnnotationScenarioAsync(scope);
        var book = Assert.Single(scope.Window.DeviceBooks).Book;
        book.ModifiedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var record = Assert.Single(s.Service.AnnotationSnapshot!.Records);
        s.Service.NotesReader = _ => Task.FromResult<IReadOnlyList<KindleClipping>>([new()
        {
            Id = "kindle-db:" + record.AnnotationId, BookTitle = book.Title,
            Type = KindleClippingType.Highlight, SourceBook = record.Book,
            StartPosition = record.Start, EndPosition = record.End, IsReadOnly = true
        }]);
        var export = s.Service.ExportHandler;
        var release = new TaskCompletionSource<string>();
        s.Service.ExportHandler = _ => release.Task;
        scope.Call("RequestKindleClippingReload", s.Device, false);
        var read = scope.Call<Task>("RefreshReadingMaterialsAsync");
        await Until(() => AnnotationTasks(scope).GetSnapshot().Any(task => task.Title == "读取 Kindle 划线原文"));
        var task = Assert.Single(AnnotationTasks(scope).GetSnapshot(), task => task.Title == "读取 Kindle 划线原文");
        Assert.DoesNotContain(task.Id, scope.Field<HashSet<Guid>>("_displayOnlyTaskIds"));
        scope.Call("CancelKindleAnnotationAnalysis");
        await read;
        Assert.Equal(BackgroundTaskStatus.Canceled, Assert.Single(AnnotationTasks(scope).GetSnapshot(), item => item.Id == task.Id).Status);
        s.Service.ExportHandler = export;
        await scope.Call<Task>("RefreshReadingMaterialsAsync");
        Assert.Equal("你好，世界。😀", Assert.Single(scope.Window.ReadingMaterials).KindleClipping!.Content);
        release.SetResult(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Azw3", "native-compressed.azw3"));
    });

    private static BackgroundTaskCenterService AnnotationTasks(TestWindow scope) =>
        (BackgroundTaskCenterService)typeof(MainWindow).GetProperty("BackgroundTasks", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(scope.Window)!;
}
