using System.Security.Cryptography;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Platform.Common;
using Xunit;

namespace Libzora.Platform.Common.Tests;

public sealed class MassStorageKindleDeviceServiceTests
{
    [Fact]
    public async Task DisconnectedDeviceDoesNotReportAnEmptyVerifiedLibrary()
    {
        var root = CreateTempDirectory();
        try
        {
            var service = new MassStorageKindleDeviceService(new AppPaths(Path.Combine(root, "app")), new CountingMetadataService(), [root]);
            var device = new KindleDevice { RootPath = Path.Combine(root, "missing"), Transport = KindleTransport.MassStorage };
            await Assert.ThrowsAsync<IOException>(() => service.ScanBooksAsync(device));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task LargeLibraryRescanReusesCoverlessMetadataAndRechecksChangedFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            Directory.CreateDirectory(documents);
            for (var i = 0; i < 1000; i++) await File.WriteAllTextAsync(Path.Combine(documents, $"book-{i}.epub"), $"payload {i}");
            var metadata = new CountingMetadataService();
            var paths = new AppPaths(Path.Combine(root, "app"));
            var service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var first = await service.ScanBooksAsync(device);
            Assert.Equal(1000, first.Count);
            Assert.Equal(1000, metadata.Reads);
            // A fresh service must reuse the persisted cache, including missing covers.
            service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            Assert.Equal(1000, (await service.GetCachedBooksAsync(device)).Count);
            Assert.Empty(await service.GetCachedBooksAsync(new KindleDevice { RootPath = Path.Combine(root, "other") }));
            Assert.Equal(1000, (await service.ScanBooksAsync(device)).Count);
            Assert.Equal(1000, metadata.Reads);
            await File.AppendAllTextAsync(Path.Combine(documents, "book-0.epub"), "new edition");
            var third = await service.ScanBooksAsync(device);
            Assert.Equal(1001, metadata.Reads);
            Assert.NotEqual(first.Single(book => book.RelativePath.EndsWith("book-0.epub")).Sha256,
                third.Single(book => book.RelativePath.EndsWith("book-0.epub")).Sha256);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task LargeBookRetriesLegacyCacheOnceEvenWhenCoverIsMissing()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            Directory.CreateDirectory(documents);
            using (var file = File.Create(Path.Combine(documents, "large.epub")))
                file.SetLength(128L * 1024 * 1024 + 1);
            var paths = new AppPaths(Path.Combine(root, "app"));
            var metadata = new CountingMetadataService();
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            Assert.Equal("Coverless", Assert.Single(await service.ScanBooksAsync(device)).Title);
            Assert.Equal(1, metadata.Reads);

            var cachePath = Path.Combine(paths.Data, "kindle-scan-cache.json");
            var cache = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(cachePath))!;
            cache["Entries"]!.AsArray()[0]!.AsObject().Remove("LargeMetadataAttempted");
            await File.WriteAllTextAsync(cachePath, cache.ToJsonString());
            service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            Assert.Equal("Coverless", Assert.Single(await service.ScanBooksAsync(device)).Title);
            Assert.Equal(2, metadata.Reads);
            service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            await service.ScanBooksAsync(device);
            Assert.Equal(2, metadata.Reads);
        }
        finally { TryDelete(root); }
    }

    private sealed class CountingMetadataService : IMetadataService
    {
        public int Reads;
        public Task<BookMetadata> ReadMetadataAsync(string path, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Reads);
            return Task.FromResult(new BookMetadata { Title = "Coverless", Authors = "Author" });
        }
    }

    [Fact]
    public async Task DetectSendScanExportAndRemove_RoundTripsMountedKindle()
    {
        var root = CreateTempDirectory();
        try
        {
            var mounts = Path.Combine(root, "mounts");
            var kindle = Path.Combine(mounts, "Kindle");
            Directory.CreateDirectory(Path.Combine(kindle, "documents"));
            var service = new MassStorageKindleDeviceService(
                new AppPaths(Path.Combine(root, "appdata")),
                new FakeMetadataService(),
                [mounts],
                (_, _) => Task.CompletedTask);

            var device = Assert.Single(
                await service.DetectDevicesAsync(),
                candidate =>
                    Path.GetFullPath(candidate.RootPath).Equals(
                        Path.GetFullPath(kindle),
                        StringComparison.OrdinalIgnoreCase));
            var source = Path.Combine(root, "sample.epub");
            var bytes = "epub payload"u8.ToArray();
            await File.WriteAllBytesAsync(source, bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

            var sourceFile = new BookFile { Sha256 = hash };
            await service.SendBookAsync(device, sourceFile, source);
            var book = Assert.Single(await service.ScanBooksAsync(device));
            Assert.Equal("测试书籍", book.Title);
            Assert.Equal(hash, book.Sha256);

            var exportDirectory = Path.Combine(root, "export");
            var exported = await service.ExportBookAsync(device, book, exportDirectory);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(exported));

            var readingState = Path.ChangeExtension(Path.Combine(device.RootPath, book.RelativePath), ".sdr");
            Directory.CreateDirectory(readingState);
            await File.WriteAllTextAsync(Path.Combine(readingState, "notes"), "saved annotation");
            await service.SendBookAsync(device, sourceFile, source);
            Assert.True(Directory.Exists(readingState));
            await service.RemoveBookAsync(device, book);
            Assert.Empty(await service.ScanBooksAsync(device));
            Assert.False(Directory.Exists(readingState));
            Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(readingState)!, "libzora-reading-backup-*"));
            Directory.CreateDirectory(readingState);
            await File.WriteAllTextAsync(Path.Combine(readingState, "stale"), "old edition");
            await service.SendBookAsync(device, sourceFile, source);
            Assert.False(Directory.Exists(readingState));
            Assert.Single(await service.ScanBooksAsync(device));
            Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(readingState)!, "libzora-reading-backup-*"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task RemoveBook_RejectsTraversalOutsideDocuments()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            Directory.CreateDirectory(Path.Combine(kindle, "documents"));
            var service = new MassStorageKindleDeviceService(
                new AppPaths(Path.Combine(root, "appdata")),
                new FakeMetadataService(),
                [root]);
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RemoveBookAsync(device, new KindleBook { RelativePath = Path.Combine("..", "outside.epub") }));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task ReadAndBatchDeleteClippings_RoundTripsMountedKindle()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            Directory.CreateDirectory(documents);
            const string block = "Book (Author)\n- Your Highlight at Location 1 | Added on August 9, 2026\n\nSame quote";
            await File.WriteAllTextAsync(
                Path.Combine(documents, "My Clippings.txt"),
                $"{block}\n==========\n{block}\n==========\n");
            var service = new MassStorageKindleDeviceService(
                new AppPaths(Path.Combine(root, "appdata")),
                new FakeMetadataService(),
                [root]);
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var clippings = await service.ReadClippingsAsync(device);

            await service.DeleteClippingsAsync(device, clippings.Select(item => item.Id).ToArray());

            Assert.Empty(await service.ReadClippingsAsync(device));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Theory]
    [InlineData("Kobo", ".kobo", ReaderDeviceFamily.Kobo)]
    [InlineData("掌阅", "Books", ReaderDeviceFamily.IReader)]
    [InlineData("Hanvon", "books", ReaderDeviceFamily.Hanvon)]
    [InlineData("Reader", "Books", ReaderDeviceFamily.Generic)]
    public async Task OtherReadersRoundTripNativeEpubWithoutKindleDirectories(string name, string marker, ReaderDeviceFamily family)
    {
        var root = CreateTempDirectory();
        try
        {
            var mounts = Path.Combine(root, "mounts");
            var readerRoot = Path.Combine(mounts, name);
            Directory.CreateDirectory(Path.Combine(readerRoot, marker));
            var service = new MassStorageKindleDeviceService(new AppPaths(Path.Combine(root, "app")), new FakeMetadataService(), [mounts]);
            var device = Assert.Single(await service.DetectDevicesAsync(), candidate => Path.GetFullPath(candidate.RootPath) == Path.GetFullPath(readerRoot));
            Assert.Equal(family, device.Profile.Family);
            var source = Path.Combine(root, "sample.epub");
            await File.WriteAllTextAsync(source, "native epub payload");
            await service.SendBookAsync(device, new BookFile { Format = "epub", Sha256 = await Hashing.Sha256Async(source) }, source);
            var book = Assert.Single(await service.ScanBooksAsync(device));
            var exported = await service.ExportBookAsync(device, book, Path.Combine(root, "export"));
            Assert.Equal(await File.ReadAllBytesAsync(source), await File.ReadAllBytesAsync(exported));
            Assert.False(Directory.Exists(Path.Combine(readerRoot, "documents")));
            Assert.False(Directory.Exists(Path.Combine(readerRoot, "system")));
            await service.RemoveBookAsync(device, book);
            Assert.Empty(await service.ScanBooksAsync(device));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task CancelledResourceExportLeavesExistingDestinationIntact()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var fonts = Path.Combine(kindle, "fonts");
            Directory.CreateDirectory(fonts);
            await File.WriteAllTextAsync(Path.Combine(fonts, "reader.ttf"), "new font bytes");
            var service = new MassStorageKindleDeviceService(
                new AppPaths(Path.Combine(root, "appdata")),
                new FakeMetadataService(),
                [root]);
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var destination = Path.Combine(root, "export", "reader.ttf");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await File.WriteAllTextAsync(destination, "keep this file");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExportResourceAsync(
                device,
                new KindleDeviceResource { Kind = KindleResourceKind.Font, RelativePath = "fonts/reader.ttf" },
                destination,
                cancellation.Token));

            Assert.Equal("keep this file", await File.ReadAllTextAsync(destination));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(destination)!, "*.libzora-part"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task RootDeviceIndexReusesMetadataAndThumbnailsAcrossMachinesWithoutRewritingUnchanged()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            var thumbnails = Path.Combine(kindle, "system", "thumbnails");
            Directory.CreateDirectory(documents);
            Directory.CreateDirectory(thumbnails);

            var bookPath = Path.Combine(documents, "indexed.azw3");
            await File.WriteAllBytesAsync(bookPath, CreateAzw3HeaderWithAsin("B0INDEX001"));
            var thumbBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
            await File.WriteAllBytesAsync(Path.Combine(thumbnails, "thumbnail_B0INDEX001_EBOK_portrait.jpg"), thumbBytes);

            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var pathsA = new AppPaths(Path.Combine(root, "appA"));
            var metadataA = new CountingMetadataService();
            var serviceA = new MassStorageKindleDeviceService(pathsA, metadataA, [root]);

            var first = Assert.Single(await serviceA.ScanBooksAsync(device));
            Assert.Equal(1, metadataA.Reads);
            Assert.Equal("Coverless", first.Title);
            Assert.NotNull(first.CoverPath);

            var indexPath = Path.Combine(kindle, "libzora-index.json");
            Assert.True(File.Exists(indexPath));
            var initialWriteTime = File.GetLastWriteTimeUtc(indexPath);

            // Second scan from a completely fresh AppPaths (simulating another PC):
            // must read 0 metadata from book files, reuse title/hash, and copy only the thumbnail.
            var pathsB = new AppPaths(Path.Combine(root, "appB"));
            var metadataB = new CountingMetadataService();
            var serviceB = new MassStorageKindleDeviceService(pathsB, metadataB, [root]);

            var updates = new List<KindleScanProgress>();
            var second = Assert.Single(await serviceB.ScanBooksProgressivelyAsync(
                device,
                new InlineProgress<KindleScanProgress>(updates.Add)));

            Assert.Equal(0, metadataB.Reads);
            Assert.Equal(first.Title, second.Title);
            Assert.Equal(first.Sha256, second.Sha256);
            Assert.NotNull(second.CoverPath);
            Assert.Equal(thumbBytes, await File.ReadAllBytesAsync(second.CoverPath));

            var enumerated = Assert.Single(updates, u => u.Stage == KindleScanStage.Enumerated);
            Assert.Equal("Coverless", Assert.Single(enumerated.Books).Title);
            Assert.Equal(0, enumerated.Processed);
            Assert.Equal(1, enumerated.Total);
            var enriched = Assert.Single(updates, u => u.Stage == KindleScanStage.Enriched);
            Assert.NotNull(Assert.Single(enriched.Books).CoverPath);
            Assert.Equal(1, enriched.Processed);
            Assert.Equal(initialWriteTime, File.GetLastWriteTimeUtc(indexPath));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task DeletedLocalCoverRehydratesThumbnailWithoutRereadingBookMetadata()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            var thumbnails = Path.Combine(kindle, "system", "thumbnails");
            Directory.CreateDirectory(documents);
            Directory.CreateDirectory(thumbnails);

            await File.WriteAllBytesAsync(Path.Combine(documents, "thumb-only.azw3"), CreateAzw3HeaderWithAsin("B0THUMB001"));
            var thumbBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
            await File.WriteAllBytesAsync(Path.Combine(thumbnails, "thumbnail_B0THUMB001_EBOK_portrait.jpg"), thumbBytes);

            var paths = new AppPaths(Path.Combine(root, "app"));
            var metadata = new CountingMetadataService();
            var service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };

            var first = Assert.Single(await service.ScanBooksAsync(device));
            Assert.Equal(1, metadata.Reads);
            Assert.NotNull(first.CoverPath);

            // Simulate user/OS clearing local cover cache while keeping kindle-scan-cache.json.
            File.Delete(first.CoverPath);

            var second = Assert.Single(await service.ScanBooksAsync(device));
            Assert.Equal(1, metadata.Reads);
            Assert.NotNull(second.CoverPath);
            Assert.Equal(thumbBytes, await File.ReadAllBytesAsync(second.CoverPath));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task EmbeddedCoverWithoutDeviceThumbnailRecoversOnCrossMachineScan()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            Directory.CreateDirectory(documents);
            await File.WriteAllTextAsync(Path.Combine(documents, "embedded.epub"), "epub with embedded cover");

            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var pathsA = new AppPaths(Path.Combine(root, "appA"));
            var embeddedCover = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            var metaA = new EmbeddedCoverMetadataService(embeddedCover);
            var serviceA = new MassStorageKindleDeviceService(pathsA, metaA, [root]);

            var first = Assert.Single(await serviceA.ScanBooksAsync(device));
            Assert.Equal(1, metaA.Reads);
            Assert.NotNull(first.CoverPath);

            var pathsB = new AppPaths(Path.Combine(root, "appB"));
            var metaB = new EmbeddedCoverMetadataService(embeddedCover);
            var serviceB = new MassStorageKindleDeviceService(pathsB, metaB, [root]);

            var second = Assert.Single(await serviceB.ScanBooksAsync(device));
            Assert.Equal(1, metaB.Reads);
            Assert.Equal(first.Title, second.Title);
            Assert.Equal(first.Sha256, second.Sha256);
            Assert.NotNull(second.CoverPath);
            Assert.Equal(embeddedCover, await File.ReadAllBytesAsync(second.CoverPath));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task CachedNullCoverWithHasEmbeddedCoverRetriesAndHydrates()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            Directory.CreateDirectory(documents);
            var bookPath = Path.Combine(documents, "manga.azw3");
            await File.WriteAllTextAsync(bookPath, "large manga payload");
            var info = new FileInfo(bookPath);

            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };
            var paths = new AppPaths(Path.Combine(root, "app"));
            Directory.CreateDirectory(paths.Data);
            var cacheJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                Version = 4,
                Entries = new[]
                {
                    new
                    {
                        DeviceIdentity = device.Identity,
                        RelativePath = Path.Combine("documents", "manga.azw3"),
                        Size = info.Length,
                        ModifiedAt = (DateTimeOffset?)info.LastWriteTimeUtc,
                        Format = "azw3",
                        Sha256 = "abc123",
                        Title = "金田一少年事件簿",
                        Authors = "天樹征丸",
                        CoverPath = (string?)null,
                        ThumbnailFileName = (string?)null,
                        HasEmbeddedCover = true,
                        IsDictionary = false,
                        LargeMetadataAttempted = true
                    }
                }
            });
            await File.WriteAllTextAsync(Path.Combine(paths.Data, "kindle-scan-cache.json"), cacheJson);

            var embeddedCover = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            var meta = new EmbeddedCoverMetadataService(embeddedCover);
            var service = new MassStorageKindleDeviceService(paths, meta, [root]);

            var first = Assert.Single(await service.ScanBooksAsync(device));
            Assert.Equal(1, meta.Reads);
            Assert.NotNull(first.CoverPath);
            Assert.Equal(embeddedCover, await File.ReadAllBytesAsync(first.CoverPath));

            var second = Assert.Single(await service.ScanBooksAsync(device));
            Assert.Equal(1, meta.Reads);
            Assert.Equal(first.CoverPath, second.CoverPath);
        }
        finally { TryDelete(root); }
    }

    private sealed class EmbeddedCoverMetadataService(byte[] coverBytes) : IMetadataService
    {
        public int Reads;
        public Task<BookMetadata> ReadMetadataAsync(string path, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Reads);
            return Task.FromResult(new BookMetadata
            {
                Title = "Embedded Title",
                Authors = "Embedded Author",
                CoverBytes = coverBytes,
                CoverExtension = ".png"
            });
        }
    }

    [Fact]
    public async Task ScanSkipsSdrSidecarDirectoriesAndSendBookPrepopulatesCache()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            var decoySdr = Path.Combine(documents, "real-book.sdr");
            Directory.CreateDirectory(decoySdr);
            await File.WriteAllTextAsync(Path.Combine(decoySdr, "decoy.epub"), "not a book");

            var paths = new AppPaths(Path.Combine(root, "app"));
            var metadata = new CountingMetadataService();
            var service = new MassStorageKindleDeviceService(paths, metadata, [root]);
            var device = new KindleDevice { RootPath = kindle, Transport = KindleTransport.MassStorage };

            var source = Path.Combine(root, "sent-book.azw3");
            var payload = CreateAzw3HeaderWithAsin("B0SEND0001");
            await File.WriteAllBytesAsync(source, payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            await service.SendBookAsync(device, new BookFile { Sha256 = hash, Format = "azw3" }, source);
            var readsAfterSend = metadata.Reads;

            var books = await service.ScanBooksAsync(device);
            var book = Assert.Single(books);
            Assert.Equal("Coverless", book.Title);
            Assert.Equal(readsAfterSend, metadata.Reads);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task ReadClippingsCachesUnchangedDatabaseAndRefreshesOnModification()
    {
        var root = CreateTempDirectory();
        try
        {
            var kindle = Path.Combine(root, "Kindle");
            var documents = Path.Combine(kindle, "documents");
            var annotations = Path.Combine(kindle, "system", "ksdk", ".annotations", "amzn1.account.CACHE");
            Directory.CreateDirectory(documents);
            Directory.CreateDirectory(Path.Combine(documents, "规模_02b1ec32-aa42-4477-b395-b0dc41131082.sdr"));
            Directory.CreateDirectory(annotations);
            var database = Path.Combine(annotations, "ksdk_annotation_v1.db");

            await WriteAnnotationDbAsync(database, "第一次批注", "id-1");
            var service = new MassStorageKindleDeviceService(
                new AppPaths(Path.Combine(root, "app")),
                new FakeMetadataService(),
                [root]);
            var device = new KindleDevice
            {
                RootPath = kindle,
                VolumeSerial = "KINDLE-CACHE-NOTES",
                Transport = KindleTransport.MassStorage
            };

            var first = await service.ReadClippingsAsync(device);
            var firstNote = Assert.Single(first);
            Assert.Equal("第一次批注", firstNote.Content);

            var second = await service.ReadClippingsAsync(device);
            var secondNote = Assert.Single(second);
            Assert.Same(firstNote, secondNote);

            await Task.Delay(50);
            await WriteAnnotationDbAsync(database, "更新后的批注内容", "id-2");
            File.SetLastWriteTimeUtc(database, DateTime.UtcNow.AddSeconds(5));

            var third = await service.ReadClippingsAsync(device);
            var thirdNote = Assert.Single(third);
            Assert.Equal("更新后的批注内容", thirdNote.Content);
            Assert.NotSame(secondNote, thirdNote);
        }
        finally { TryDelete(root); }
    }

    private static byte[] CreateAzw3HeaderWithAsin(string asin)
    {
        var bytes = new byte[256];
        "BOOKMOBI"u8.CopyTo(bytes.AsSpan(60));
        "EXTH"u8.CopyTo(bytes.AsSpan(128));
        var asinBytes = System.Text.Encoding.UTF8.GetBytes(asin);
        var recordLen = 8 + asinBytes.Length;
        var headerLen = 12 + recordLen;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(132), (uint)headerLen);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(136), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(140), 113);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(144), (uint)recordLen);
        asinBytes.CopyTo(bytes.AsSpan(148));
        return bytes;
    }

    private static async Task WriteAnnotationDbAsync(string path, string noteText, string id)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = path,
                Pooling = false
            }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DROP TABLE IF EXISTS nonsyncable_annotations;
            CREATE TABLE nonsyncable_annotations (
                annotation_id TEXT NOT NULL,
                book_id TEXT NOT NULL,
                dataset INTEGER NOT NULL,
                start_position TEXT,
                end_position TEXT,
                created_time INTEGER NOT NULL,
                modified_time INTEGER NOT NULL,
                serialized_payload TEXT NOT NULL
            );
            INSERT INTO nonsyncable_annotations VALUES (
                $id,
                '02b1ec32-aa42-4477-b395-b0dc41131082-EBOK-Gui_Mo:97D7128C-0',
                3,
                '{"longPosition":"40689","shortPosition":40689}',
                '{"longPosition":"41018","shortPosition":41018}',
                1793450100000,
                1793450100001,
                $payload
            );
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$payload", System.Text.Json.JsonSerializer.Serialize(new
        {
            book_data = new { guid = "Gui_Mo:97D7128C" },
            created_time = 1793450100000L,
            last_modified = 1793450100001L,
            start_position = new { longPosition = "40689", shortPosition = 40689 },
            end_position = new { longPosition = "41018", shortPosition = 41018 },
            json_metadata = System.Text.Json.JsonSerializer.Serialize(new { note_text = noteText }),
            type = "NOTE"
        }));
        await command.ExecuteNonQueryAsync();
    }

    private sealed class InlineProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private sealed class FakeMetadataService : IMetadataService
    {
        public Task<BookMetadata> ReadMetadataAsync(string path, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BookMetadata { Title = "测试书籍", Authors = "测试作者" });
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "LibzoraPlatformTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch { }
    }
}
