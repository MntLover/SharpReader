using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task CoverlessReadyAzw3GetsGeneratedCoverWithoutChangingSourceOrIdentity() => Run(async () =>
    {
        var converter = new CoverTransferConverter();
        await using var scope = await TestWindow.Create(formatConverter: converter);
        var (book, source) = await CreateCoverTransferBook(scope, "azw3");
        var before = await File.ReadAllBytesAsync(source);
        var thumbnailName = await KindleThumbnailService.ReadThumbnailFileNameAsync(source);
        var prepared = await PrepareCoverTransfer(scope, book);
        var cover = TransferProperty<string>(prepared, "CoverOverridePath");
        Assert.Equal(source, TransferProperty<string>(prepared, "SourcePath"));
        Assert.Equal(TitleCoverService.CreatePng(book.Title), await File.ReadAllBytesAsync(cover));
        Assert.Equal(0, converter.Calls);
        ((IDisposable)prepared).Dispose();
        Assert.False(File.Exists(cover));
        Assert.Equal(before, await File.ReadAllBytesAsync(source));
        Assert.Equal(thumbnailName, await KindleThumbnailService.ReadThumbnailFileNameAsync(source));
    });

    [Fact]
    public Task ExistingLibraryCoverIsPreservedWhenSending() => Run(async () =>
    {
        await using var scope = await TestWindow.Create(formatConverter: new CoverTransferConverter());
        var (book, source) = await CreateCoverTransferBook(scope, "azw3");
        var cover = Path.Combine(scope.Paths.Covers, "original.png");
        await File.WriteAllBytesAsync(cover, TitleCoverService.CreatePng("Existing artwork"));
        book.CoverPath = Path.GetRelativePath(scope.Paths.Data, cover);
        var prepared = await PrepareCoverTransfer(scope, book);
        Assert.Equal(cover, TransferProperty<string>(prepared, "CoverOverridePath"));
        ((IDisposable)prepared).Dispose();
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(cover));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EpubConversionGeneratesOnlyMissingCoversAndPassesArtworkToConverter(bool embeddedCover) => Run(async () =>
    {
        var converter = new CoverTransferConverter();
        await using var scope = await TestWindow.Create(formatConverter: converter);
        var (book, source) = await CreateCoverTransferBook(scope, "epub", embeddedCover);
        var sourceHash = await Hashing.Sha256Async(source);
        var prepared = await PrepareCoverTransfer(scope, book);
        var cover = TransferProperty<string?>(prepared, "CoverOverridePath");
        Assert.Equal(1, converter.Calls);
        if (embeddedCover)
        {
            Assert.Null(cover);
            Assert.Null(converter.Metadata!.CoverPath);
        }
        else
        {
            Assert.NotNull(cover);
            Assert.Equal(cover, converter.Metadata!.CoverPath);
            Assert.Equal(TitleCoverService.CreatePng(book.Title), converter.CoverBytes);
        }
        var converted = TransferProperty<string>(prepared, "SourcePath");
        Assert.NotEqual(source, converted);
        ((IDisposable)prepared).Dispose();
        Assert.False(File.Exists(converted));
        if (cover is not null) Assert.False(File.Exists(cover));
        Assert.Equal(sourceHash, await Hashing.Sha256Async(source));
    });

    [Fact]
    public Task GeneratedCoverIsCleanedUpWhenConversionIsCanceled() => Run(async () =>
    {
        var converter = new CoverTransferConverter { CancelConversion = true };
        await using var scope = await TestWindow.Create(formatConverter: converter);
        var (book, source) = await CreateCoverTransferBook(scope, "epub");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PrepareCoverTransfer(scope, book));
        Assert.NotNull(converter.Metadata!.CoverPath);
        Assert.False(File.Exists(converter.Metadata.CoverPath));
        Assert.True(File.Exists(source));
    });

    [Fact]
    public Task Azw3WithoutThumbnailIdentityIsPreparedWithGeneratedArtwork() => Run(async () =>
    {
        var converter = new CoverTransferConverter();
        await using var scope = await TestWindow.Create(formatConverter: converter);
        var (book, source) = await CreateCoverTransferBook(scope, "azw3", hasIdentity: false);
        var prepared = await PrepareCoverTransfer(scope, book);
        Assert.Equal(1, converter.Calls);
        Assert.NotNull(converter.Metadata!.CoverPath);
        Assert.NotEqual(source, TransferProperty<string>(prepared, "SourcePath"));
        ((IDisposable)prepared).Dispose();
        Assert.True(File.Exists(source));
    });

    private static async Task<object> PrepareCoverTransfer(TestWindow scope, Book book)
    {
        var task = scope.Call<Task>("PrepareKindleTransferAsync", Reader(scope, "COVER-TRANSFER", ReaderDeviceProfiles.Kindle),
            book, null, CancellationToken.None, null);
        await task;
        return task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    private static T TransferProperty<T>(object prepared, string name) => (T)prepared.GetType().GetProperty(name)!.GetValue(prepared)!;

    private static async Task<(Book Book, string Source)> CreateCoverTransferBook(TestWindow scope, string format,
        bool embeddedCover = false, bool hasIdentity = true)
    {
        var source = Path.Combine(scope.Paths.Library, "cover-transfer." + format);
        const string title = "高性价比人生指南";
        if (format == "epub")
        {
            using var archive = ZipFile.Open(source, ZipArchiveMode.Create);
            void WriteEntry(string name, string contents)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(contents);
            }
            WriteEntry("mimetype", "application/epub+zip");
            WriteEntry("META-INF/container.xml", "<container xmlns='urn:oasis:names:tc:opendocument:xmlns:container'><rootfiles><rootfile full-path='content.opf'/></rootfiles></container>");
            WriteEntry("content.opf", $"<package xmlns='http://www.idpf.org/2007/opf' version='2.0'><metadata xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:title>{title}</dc:title>{(embeddedCover ? "<meta name='cover' content='cover'/>" : "")}</metadata><manifest><item id='body' href='body.xhtml' media-type='application/xhtml+xml'/>{(embeddedCover ? "<item id='cover' href='cover.png' media-type='image/png'/>" : "")}</manifest><spine><itemref idref='body'/></spine></package>");
            WriteEntry("body.xhtml", "<html xmlns='http://www.w3.org/1999/xhtml'><body><p>Test body remains unchanged.</p></body></html>");
            if (embeddedCover)
            {
                using var image = archive.CreateEntry("cover.png").Open();
                image.Write(TitleCoverService.CreatePng("Original embedded cover"));
            }
        }
        else
        {
            var bytes = new byte[2048];
            Encoding.ASCII.GetBytes("BOOKMOBI").CopyTo(bytes, 60);
            if (hasIdentity)
            {
                var asin = Encoding.ASCII.GetBytes("cover-transfer-test");
                Encoding.ASCII.GetBytes("EXTH").CopyTo(bytes, 100);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(104), 20 + asin.Length);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(108), 1);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(112), 113);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(116), 8 + asin.Length);
                asin.CopyTo(bytes, 120);
            }
            await File.WriteAllBytesAsync(source, bytes);
        }
        var book = new Book { Title = title, Authors = "Test Author" };
        book.Files.Add(new BookFile { BookId = book.Id, Format = format, RelativePath = Path.GetRelativePath(scope.Paths.Data, source),
            Size = new FileInfo(source).Length, Sha256 = await Hashing.Sha256Async(source) });
        return (book, source);
    }

    private sealed class CoverTransferConverter : IBookFormatConverter
    {
        public int Calls { get; private set; }
        public FormatConversionMetadata? Metadata { get; private set; }
        public byte[]? CoverBytes { get; private set; }
        public bool CancelConversion { get; init; }
        public async Task ConvertAsync(string sourcePath, string destinationPath, IProgress<FormatConversionProgress>? progress = null,
            CancellationToken cancellationToken = default, FormatConversionMetadata? metadata = null)
        {
            Calls++;
            Metadata = metadata;
            if (metadata?.CoverPath is { } cover) CoverBytes = await File.ReadAllBytesAsync(cover, cancellationToken);
            if (CancelConversion) throw new OperationCanceledException();
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Azw3", "native-compressed.azw3"), destinationPath);
        }
    }
}
