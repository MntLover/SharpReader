using System.Buffers.Binary;
using Libzora.Core;
using Libzora.Infrastructure;
using SkiaSharp;

namespace Libzora.Tests;

public sealed class KindleThumbnailEncodingTests
{
    [Theory]
    [InlineData(SKEncodedImageFormat.Webp)]
    [InlineData(SKEncodedImageFormat.Png)]
    public void ThumbnailIsRealJpegWithTransparencyFlattenedOntoWhite(SKEncodedImageFormat format)
    {
        using var source = new SKBitmap(20, 30);
        source.Erase(SKColors.Transparent);
        source.SetPixel(10, 15, SKColors.Red);
        using var input = source.Encode(format, 100);
        var result = KindleThumbnailService.EncodeJpeg(input.ToArray());
        Assert.NotNull(result);
        Assert.Equal(0xff, result[0]);
        Assert.Equal(0xd8, result[1]);
        using var decoded = SKBitmap.Decode(result);
        Assert.Equal(20, decoded.Width);
        Assert.Equal(30, decoded.Height);
        var background = decoded.GetPixel(0, 0);
        Assert.True(background.Red > 240 && background.Green > 240 && background.Blue > 240);
    }

    [Fact]
    public async Task CoverlessBookUsesTheExistingTitleLandscapeCoverAsItsKindleJpeg()
    {
        var book = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Azw3", "native-compressed.azw3");
        const string title = "高性价比人生指南";
        var thumbnail = await KindleThumbnailService.CreateAsync(book, new CoverMetadata(new BookMetadata { Title = title }));
        Assert.NotNull(thumbnail);
        var cover = TitleCoverService.CreatePng(title);
        Assert.Equal(KindleThumbnailService.EncodeJpeg(cover), thumbnail.JpegBytes);
        Assert.EndsWith("_portrait.jpg", thumbnail.FileName);
        using var image = SKBitmap.Decode(thumbnail.JpegBytes);
        Assert.Equal(600, image.Width);
        Assert.Equal(900, image.Height);
        var output = Environment.GetEnvironmentVariable("LIBZORA_COVER_ARTIFACTS");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, "generated-cover.png"), cover);
            await File.WriteAllBytesAsync(Path.Combine(output, "kindle-thumbnail.jpg"), thumbnail.JpegBytes);
        }
    }

    [Fact]
    public async Task ExistingEmbeddedCoverWinsOverTheGeneratedFallback()
    {
        var book = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Azw3", "native-compressed.azw3");
        using var original = new SKBitmap(10, 20);
        original.Erase(SKColors.Blue);
        using var encoded = original.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = encoded.ToArray();
        var thumbnail = await KindleThumbnailService.CreateAsync(book, new CoverMetadata(new BookMetadata { Title = "Book", CoverBytes = bytes }));
        Assert.NotNull(thumbnail);
        Assert.Equal(KindleThumbnailService.EncodeJpeg(bytes), thumbnail.JpegBytes);
    }

    [Fact]
    public async Task MetadataReadsPngFromKindleCoverRecord()
    {
        var directory = TestHelpers.CreateTempDirectory();
        try
        {
            var cover = TitleCoverService.CreatePng("Existing PNG cover");
            const int firstRecord = 96;
            const int imageRecord = 256;
            const int mobi = firstRecord + 16;
            const int exth = mobi + 0x70;
            var bytes = new byte[imageRecord + cover.Length];
            "BOOKMOBI"u8.CopyTo(bytes.AsSpan(60));
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(76), 2);
            WriteNumber(78, firstRecord);
            WriteNumber(86, imageRecord);
            "MOBI"u8.CopyTo(bytes.AsSpan(mobi));
            WriteNumber(mobi + 0x5C, 1);
            "EXTH"u8.CopyTo(bytes.AsSpan(exth));
            WriteNumber(exth + 4, 24);
            WriteNumber(exth + 8, 1);
            WriteNumber(exth + 12, 201);
            WriteNumber(exth + 16, 12);
            cover.CopyTo(bytes, imageRecord);
            var book = Path.Combine(directory, "existing-cover.azw3");
            await File.WriteAllBytesAsync(book, bytes);

            var metadata = await new BookMetadataService().ReadMetadataAsync(book);
            Assert.Equal(".png", metadata.CoverExtension);
            Assert.Equal(cover, metadata.CoverBytes);

            void WriteNumber(int offset, uint number) => BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset), number);
        }
        finally { TestHelpers.TryDelete(directory); }
    }

    private sealed class CoverMetadata(BookMetadata metadata) : IMetadataService
    {
        public Task<BookMetadata> ReadMetadataAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(metadata);
    }

    [Fact]
    public void InvalidImageDoesNotProduceAnInvalidThumbnail()
    {
        Assert.Null(KindleThumbnailService.EncodeJpeg([1, 2, 3, 4]));
    }
}
