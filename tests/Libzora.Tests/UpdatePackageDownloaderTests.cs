using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Libzora.Core;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Tests;

public sealed class UpdatePackageDownloaderTests
{
    [Fact]
    public async Task DownloadsRangesConcurrentlyAndResumesExistingSegment()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var bytes = Payload(4 * 1024 * 1024 + 3);
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var destination = Path.Combine(root, "installer.exe");
            var parts = destination + ".parts-" + hash + "-" + bytes.Length;
            Directory.CreateDirectory(parts);
            await File.WriteAllBytesAsync(Path.Combine(parts, "0.part"), bytes[..4096]);
            using var handler = new RangeHandler(bytes);
            using var client = new HttpClient(handler);
            var asset = new AppUpdateAsset("installer.exe", new Uri("https://example.test/installer.exe"), bytes.Length);
            var progress = new List<AppUpdateDownloadProgress>();

            var result = await new UpdatePackageDownloader(client).DownloadAsync(asset, destination, hash,
                new TestHelpers.InlineProgress<AppUpdateDownloadProgress>(progress.Add), CancellationToken.None);

            Assert.Equal(bytes, await File.ReadAllBytesAsync(result));
            Assert.Contains(handler.Ranges, range => range.From == 4096);
            Assert.Equal(4, handler.Ranges.Count(range => range.To != 0));
            Assert.All(handler.RangeVersions, version => Assert.Equal(HttpVersion.Version11, version));
            Assert.True(handler.MaximumConcurrent > 1);
            Assert.Equal(100, progress.Last().Percentage);
            Assert.False(Directory.Exists(parts));
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Fact]
    public async Task CanceledDownloadKeepsSegmentsAndResumesOnNextAttempt()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var bytes = Payload(4 * 1024 * 1024 + 3);
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var destination = Path.Combine(root, "installer.exe");
            var parts = destination + ".parts-" + hash + "-" + bytes.Length;
            var asset = new AppUpdateAsset("installer.exe", new Uri("https://example.test/installer"), bytes.Length);
            using var cancellation = new CancellationTokenSource();
            using (var firstHandler = new RangeHandler(bytes))
            using (var firstClient = new HttpClient(firstHandler))
            {
                var progress = new TestHelpers.InlineProgress<AppUpdateDownloadProgress>(value =>
                {
                    if (value.BytesReceived > 0) cancellation.Cancel();
                });
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    new UpdatePackageDownloader(firstClient).DownloadAsync(asset, destination, hash, progress, cancellation.Token));
            }
            Assert.False(File.Exists(destination));
            var expectedOffsets = Directory.GetFiles(parts, "*.part")
                .Select(path => (Index: int.Parse(Path.GetFileNameWithoutExtension(path)), Length: new FileInfo(path).Length))
                .Where(part => part.Length > 0 && part.Length < bytes.Length / 4)
                .Select(part => bytes.Length / 4L * part.Index + part.Length).ToArray();
            Assert.NotEmpty(expectedOffsets);
            using var secondHandler = new RangeHandler(bytes);
            using var secondClient = new HttpClient(secondHandler);

            await new UpdatePackageDownloader(secondClient).DownloadAsync(asset, destination, hash, null, CancellationToken.None);

            Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
            Assert.Contains(secondHandler.Ranges, range => expectedOffsets.Contains(range.From));
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Fact]
    public async Task RangeDownloadRejectsWrongChecksumAndRemovesUntrustedSegments()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var bytes = Payload(4096);
            var hash = new string('0', 64);
            var destination = Path.Combine(root, "installer.exe");
            var asset = new AppUpdateAsset("installer.exe", new Uri("https://example.test/installer"), bytes.Length);
            using var handler = new RangeHandler(bytes);
            using var client = new HttpClient(handler);

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new UpdatePackageDownloader(client).DownloadAsync(asset, destination, hash, null, CancellationToken.None));

            Assert.False(File.Exists(destination));
            Assert.False(Directory.Exists(destination + ".parts-" + hash + "-" + bytes.Length));
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FallsBackToFullDownloadIfRangesAreUnsupported(bool failAfterProbe)
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var bytes = Payload(128 * 1024);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            using var handler = new RangeHandler(bytes) { IgnoreRanges = !failAfterProbe, IgnoreAfterProbe = failAfterProbe };
            using var client = new HttpClient(handler);
            var destination = Path.Combine(root, "installer.exe");
            var asset = new AppUpdateAsset("installer.exe", new Uri("https://example.test/installer.exe"), bytes.Length);

            await new UpdatePackageDownloader(client).DownloadAsync(asset, destination, hash, null, CancellationToken.None);

            Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
            Assert.Equal(1, handler.FullRequests);
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Fact]
    public async Task UsesFastestAvailableMirrorThroughTheSameClient()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var bytes = Payload(1000);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            using var handler = new RangeHandler(bytes) { SlowHost = "slow.test" };
            using var client = new HttpClient(handler);
            var asset = new AppUpdateAsset("installer.exe", new Uri("https://slow.test/installer"), bytes.Length)
            { MirrorUrls = [new Uri("https://fast.test/installer")] };
            var destination = Path.Combine(root, "installer.exe");

            await new UpdatePackageDownloader(client).DownloadAsync(asset, destination, hash, null, CancellationToken.None);

            Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
            Assert.Contains(handler.Ranges, range => range.Host == "fast.test" && range.To != 0);
            Assert.DoesNotContain(handler.Ranges, range => range.Host == "slow.test" && range.To != 0);
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Fact]
    public async Task TriesAnotherMirrorWhenTheFastestDownloadFails()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var bytes = Payload(1000);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            using var handler = new RangeHandler(bytes) { SlowHost = "slow.test", FailDownloadsHost = "fast.test" };
            using var client = new HttpClient(handler);
            var asset = new AppUpdateAsset("installer.exe", new Uri("https://fast.test/installer"), bytes.Length)
            { MirrorUrls = [new Uri("https://slow.test/installer")] };
            var destination = Path.Combine(root, "installer.exe");

            await new UpdatePackageDownloader(client).DownloadAsync(asset, destination, hash, null, CancellationToken.None);

            Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
            Assert.Contains(handler.Ranges, range => range.Host == "slow.test" && range.To != 0);
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Fact]
    public void EmptyProxyUsesSystemDefaultsAndConfiguredProxyIsUsed()
    {
        using var system = UpdateService.CreateProxyHandler("");
        using var configured = UpdateService.CreateProxyHandler("http://127.0.0.1:7890");
        Assert.True(system.UseProxy);
        Assert.Null(system.Proxy);
        Assert.True(configured.UseProxy);
        Assert.Equal(new Uri("http://127.0.0.1:7890"), configured.Proxy!.GetProxy(new Uri("https://example.com")));
    }

    [Fact]
    public async Task HttpsRequestConnectsThroughTheConfiguredProxy()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var handler = UpdateService.CreateProxyHandler($"http://127.0.0.1:{port}");
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        var request = client.GetAsync("https://example.test/installer");
        using var connection = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var firstLine = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var response = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n");
        await stream.WriteAsync(response);
        await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await request);
        Assert.Equal("CONNECT example.test:443 HTTP/1.1", firstLine);
    }

    private static byte[] Payload(int length)
    {
        var bytes = new byte[length];
        new Random(42).NextBytes(bytes);
        return bytes;
    }

    private sealed class RangeHandler(byte[] bytes) : HttpMessageHandler
    {
        private int _active;
        private int _maximum;
        private int _fullRequests;
        public bool IgnoreRanges { get; init; }
        public bool IgnoreAfterProbe { get; init; }
        public string? SlowHost { get; init; }
        public string? FailDownloadsHost { get; init; }
        public int MaximumConcurrent => _maximum;
        public int FullRequests => _fullRequests;
        public ConcurrentQueue<(string Host, long From, long To)> Ranges { get; } = new();
        public ConcurrentQueue<Version> RangeVersions { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var range = request.Headers.Range?.Ranges.SingleOrDefault();
            var from = range?.From ?? 0;
            var to = range?.To ?? bytes.Length - 1;
            if (range is null) Interlocked.Increment(ref _fullRequests);
            else
            {
                Ranges.Enqueue((request.RequestUri!.Host, from, to));
                if (to != 0) RangeVersions.Enqueue(request.Version);
            }
            var active = Interlocked.Increment(ref _active);
            int maximum;
            do { maximum = _maximum; if (active <= maximum) break; }
            while (Interlocked.CompareExchange(ref _maximum, active, maximum) != maximum);
            try
            {
                await Task.Delay(request.RequestUri!.Host == SlowHost ? 100 : 15, token);
                if (request.RequestUri.Host == FailDownloadsHost && (range is null || to != 0))
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                if (range is null || IgnoreRanges || IgnoreAfterProbe && to != 0)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                var length = checked((int)(to - from + 1));
                var content = new StreamContent(new MemoryStream(bytes, checked((int)from), length, writable: false));
                content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, bytes.Length);
                return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
            }
            finally { Interlocked.Decrement(ref _active); }
        }
    }
}
