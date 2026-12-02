using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Tests;

public sealed class StorageUsageServiceTests
{
    [Fact]
    public void MeasuresActiveDataAndKeepsExecutableOutOfTotal()
    {
        using var fixture = new StorageFixture();
        fixture.Write("data/library/book.epub", 10);
        fixture.Write("data/dictionaries/dict.dat", 20);
        fixture.Write("data/fonts/font.ttf", 30);
        fixture.Write("data/reader-cache/layout/page.dat", 40);
        fixture.Write("data/reader-cache/import-staging/upload.dat", 50);
        fixture.Write("data/covers/cover.jpg", 60);
        fixture.Write("data/logs/log.txt", 70);
        fixture.Write("data/trash/book.epub", 80);
        fixture.Write("backups/archive.libzora", 90);
        fixture.Write("data/libzora.db", 100);
        fixture.Write("Libzora.exe", 1000);

        var snapshot = new StorageUsageService(fixture.Paths).Measure();

        Assert.False(snapshot.IsIncomplete);
        Assert.Equal(550, snapshot.TotalBytes);
        Assert.Equal(110, snapshot.ClearableCacheBytes);
        Assert.Equal(220, snapshot.Categories.Single(x => x.Key == "cache").Bytes);
        Assert.Equal(170, snapshot.Categories.Single(x => x.Key == "backupsTrash").Bytes);
        Assert.Equal(100, snapshot.Categories.Single(x => x.Key == "other").Bytes);
    }

    [Fact]
    public void CleanupRemovesOnlyReaderCacheAndLogsAndPreservesImportStaging()
    {
        using var fixture = new StorageFixture();
        var cache = fixture.Write("data/reader-cache/layout/page.dat", 40);
        var log = fixture.Write("data/logs/log.txt", 70);
        var import = fixture.Write("data/reader-cache/import-staging/upload.dat", 50);
        var book = fixture.Write("data/library/book.epub", 10);
        var cover = fixture.Write("data/covers/cover.jpg", 60);
        var backup = fixture.Write("backups/archive.libzora", 90);
        var service = new StorageUsageService(fixture.Paths);

        Assert.True(service.ClearCache());

        Assert.False(File.Exists(cache));
        Assert.False(File.Exists(log));
        Assert.True(File.Exists(import));
        Assert.True(File.Exists(book));
        Assert.True(File.Exists(cover));
        Assert.True(File.Exists(backup));
        Assert.Equal(0, service.Measure().ClearableCacheBytes);
    }

    [Fact]
    public void MeasurementHonorsCancellation()
    {
        using var fixture = new StorageFixture();
        fixture.Write("data/library/book.epub", 1);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => new StorageUsageService(fixture.Paths).Measure(cancellation.Token));
    }

    [Fact]
    public void CleanupDoesNotFollowLinkedDataDirectory()
    {
        if (OperatingSystem.IsWindows()) return; // Windows symlink creation requires an enabled developer policy or privilege.
        using var fixture = new StorageFixture();
        using var external = new StorageFixture();
        var outside = external.Write("reader-cache/keep.txt", 8);
        Directory.CreateDirectory(fixture.Paths.Root);
        Directory.CreateSymbolicLink(fixture.Paths.Data, external.Paths.Root);

        var service = new StorageUsageService(fixture.Paths);

        Assert.False(service.ClearCache());
        Assert.True(File.Exists(outside));
    }

    private sealed class StorageFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "libzora-storage-tests", Guid.NewGuid().ToString("N"));
        public AppPaths Paths => new(_root);

        public string Write(string relativePath, int size)
        {
            var path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[size]);
            return path;
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
