using Avalonia.Controls;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task KindleFullSyncReportsSkippedAnnotationsAfterImportingNewBook() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        var source = Libzora.TestFixtures.PdfFixture.Write(scope.Paths.ReaderCache, outline: false);
        var metadata = await new BookMetadataService().ReadMetadataAsync(source);
        var device = Reader(scope, "KINDLE-SKIPPED-PDF", ReaderDeviceProfiles.Kindle);
        var deviceBook = new KindleBook
        {
            RelativePath = "documents/fixture.pdf", Format = "pdf",
            Title = metadata.Title ?? "Fixture", Authors = metadata.Authors ?? ""
        };
        var time = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
        var bookmark = new KindleAnnotationRecord("fixture-bookmark",
            new KindleAnnotationBookIdentity("fixture-pdf-book", null, null),
            2, KindleClippingType.Bookmark, 1, 1, time, time, "", "{}", deviceBook.Title);
        var service = new ReaderService
        {
            Devices = [device], CachedBooks = [deviceBook],
            BooksReader = _ => Task.FromResult<IReadOnlyList<KindleBook>>([deviceBook]),
            ExportHandler = _ => Task.FromResult(source),
            AnnotationSnapshot = new("system/ksdk/.annotations/fixture/ksdk_annotation_v1.db", new string('a', 64), [bookmark])
        };
        await UseReaderServiceAsync(scope, service);
        await scope.Call<Task>("RefreshDevicesAsync", true, CancellationToken.None);
        scope.Call("ShowStage3Page", scope.Get<Grid>("DevicePage"), null);
        var run = scope.Call<Task>("RunKindleFullSyncAsync", device);
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Get<Control>("MessageOverlay").IsVisible);
        Assert.Contains("导入电脑 1 本", scope.Get<TextBlock>("MessageBodyText").Text);
        Assert.Contains("PDF 批注和书签暂不支持同步，PDF 文件仍可双向传输。", scope.Get<TextBlock>("MessageBodyText").Text);
        Assert.Contains($"未处理的书籍：《{deviceBook.Title}》", scope.Get<TextBlock>("MessageBodyText").Text);
        scope.Get<Button>("MessageOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await run;

        var recheck = scope.Call<Task>("RunKindleFullSyncAsync", device);
        await Until(() => scope.Get<Control>("MessageOverlay").IsVisible);
        Assert.Contains("没有发现可安全同步的差异", scope.Get<TextBlock>("MessageBodyText").Text);
        Assert.Contains("PDF 批注和书签暂不支持同步，PDF 文件仍可双向传输。", scope.Get<TextBlock>("MessageBodyText").Text);
        Assert.Contains($"未处理的书籍：《{deviceBook.Title}》", scope.Get<TextBlock>("MessageBodyText").Text);
        Assert.Equal(0, service.AnnotationWriteRequests);
        scope.Get<Button>("MessageOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await recheck;
    });
}
