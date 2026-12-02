using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Libzora.Core;

namespace Libzora.Infrastructure;

/// <summary>Downloads public release assets; incomplete ranges are reusable only for the same checksum and size.</summary>
internal sealed class UpdatePackageDownloader(HttpClient client)
{
    private const int SegmentCount = 4;
    private const long MinimumParallelSize = 4 * 1024 * 1024;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(60);

    public async Task<string> DownloadAsync(AppUpdateAsset asset, string destination, string hash,
        IProgress<AppUpdateDownloadProgress>? progress, CancellationToken token)
    {
        var candidates = new[] { asset.DownloadUrl }.Concat(asset.MirrorUrls).Distinct().Take(5).ToArray();
        // Probe actual paths through the configured proxy; language/account region is not a latency measurement.
        var probes = await Task.WhenAll(candidates.Select(uri => ProbeAsync(uri, token)));
        token.ThrowIfCancellationRequested();
        var usable = probes.Where(p => p is not null).Select(p => p!).OrderBy(p => p.Elapsed).ToArray();
        if (usable.Length == 0) throw new HttpRequestException("无法连接更新下载地址，请检查网络或代理设置。");

        Exception? failure = null;
        foreach (var source in usable)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (source.SupportsRanges && source.Length is > 0)
                {
                    try { return await DownloadRangesAsync(source, destination, hash, progress, token); }
                    catch (Exception ex) when (ex is RangeResponseException or HttpRequestException)
                    {
                        // The server may reject ranges or HTTP/1.1; retain pieces until a full download succeeds.
                        var result = await DownloadSingleAsync(source.Url, asset.Size, destination, hash, progress, token);
                        DeleteDirectory(destination + ".parts-" + hash.ToLowerInvariant() + "-" + source.Length.Value);
                        return result;
                    }
                }
                return await DownloadSingleAsync(source.Url, asset.Size, destination, hash, progress, token);
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
            {
                failure = ex;
            }
        }
        throw new HttpRequestException("所有可用更新下载地址均失败，请检查网络或代理设置后重试。", failure);
    }

    private async Task<Probe?> ProbeAsync(Uri uri, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            using var request = NewRequest(uri);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            var timer = Stopwatch.StartNew();
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || HasContentEncoding(response)) return null;
            var range = response.Content.Headers.ContentRange;
            var supports = response.StatusCode == HttpStatusCode.PartialContent
                && range is { From: 0, To: 0, Length: > 0 } && range.Unit == "bytes";
            // A malformed partial response is not a valid whole-object response.
            if (response.StatusCode == HttpStatusCode.PartialContent && !supports) return null;
            if (!supports && response.StatusCode != HttpStatusCode.OK) return null;
            return new Probe(uri, supports, supports ? range!.Length : response.Content.Headers.ContentLength, timer.Elapsed);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private async Task<string> DownloadRangesAsync(Probe source, string destination, string hash,
        IProgress<AppUpdateDownloadProgress>? progress, CancellationToken token)
    {
        var length = source.Length!.Value;
        var count = length >= MinimumParallelSize ? SegmentCount : 1;
        var directory = destination + ".parts-" + hash.ToLowerInvariant() + "-" + length;
        Directory.CreateDirectory(directory);
        var segments = new Segment[count];
        long received = 0;
        for (var i = 0; i < count; i++)
        {
            var start = length / count * i;
            var end = i == count - 1 ? length - 1 : length / count * (i + 1) - 1;
            var path = Path.Combine(directory, i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".part");
            var existing = File.Exists(path) ? new FileInfo(path).Length : 0;
            if (existing > end - start + 1) { File.Delete(path); existing = 0; }
            segments[i] = new Segment(path, start, end, existing);
            received += existing;
        }

        var progressGate = new object();
        void Report(long bytes)
        {
            lock (progressGate)
            {
                received += bytes;
                progress?.Report(new AppUpdateDownloadProgress(received, length));
            }
        }
        Report(0);
        await Task.WhenAll(segments.Select(segment => DownloadSegmentAsync(source.Url, segment, length, Report, token)));

        var partial = destination + ".partial";
        try
        {
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                foreach (var segment in segments)
                {
                    await using var input = new FileStream(segment.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                        81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await input.CopyToAsync(output, token);
                }
            }
            if (!await HashMatchesAsync(partial, hash, token))
            {
                DeleteDirectory(directory);
                throw new InvalidDataException("更新包 SHA256 校验失败，下载内容可能不完整或已被篡改。");
            }
            File.Move(partial, destination, overwrite: true);
            DeleteDirectory(directory);
            progress?.Report(new AppUpdateDownloadProgress(length, length));
            return destination;
        }
        finally { DeleteFile(partial); }
    }

    private async Task DownloadSegmentAsync(Uri uri, Segment segment, long total, Action<long> report, CancellationToken token)
    {
        var expectedLength = segment.End - segment.Start + 1;
        if (segment.Existing == expectedLength) return;
        var current = segment.Existing;
        // Retry from the last persisted byte after a transient disconnect.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var request = NewRequest(uri);
                // HTTP/2 can multiplex all ranges on one TCP connection, which
                // leaves cross-region packet loss limiting the entire transfer.
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
                request.Headers.Range = new RangeHeaderValue(segment.Start + current, segment.End);
                using var response = await SendHeadersAsync(request, token);
                var range = response.Content.Headers.ContentRange;
                if (response.StatusCode != HttpStatusCode.PartialContent || HasContentEncoding(response)
                    || range?.From != segment.Start + current || range.To != segment.End
                    || range.Length != total || range.Unit != "bytes")
                    throw new RangeResponseException();
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(segment.Path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None,
                    81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                output.Position = current;
                var buffer = new byte[81920];
                while (current < expectedLength)
                {
                    var read = await ReadAsync(input, buffer.AsMemory(0, (int)Math.Min(buffer.Length, expectedLength - current)), token);
                    if (read == 0) throw new IOException("更新包分段下载中断。");
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    current += read;
                    report(read);
                }
                return;
            }
            catch (RangeResponseException) { throw; }
            catch (Exception ex) when (attempt < 2 && !token.IsCancellationRequested
                && ex is HttpRequestException or IOException or OperationCanceledException or TimeoutException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300 * (attempt + 1)), token);
            }
            catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("更新下载连接超时。", ex);
            }
        }
    }

    private async Task<string> DownloadSingleAsync(Uri uri, long size, string destination, string hash,
        IProgress<AppUpdateDownloadProgress>? progress, CancellationToken token)
    {
        var partial = destination + ".partial";
        try
        {
            using var request = NewRequest(uri);
            using var response = await SendHeadersAsync(request, token);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.OK || HasContentEncoding(response))
                throw new HttpRequestException("更新服务器未返回完整文件。");
            var total = response.Content.Headers.ContentLength is > 0 ? response.Content.Headers.ContentLength : size > 0 ? size : null;
            long received = 0;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    var read = await ReadAsync(input, buffer, token);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    received += read;
                    progress?.Report(new AppUpdateDownloadProgress(received, total));
                }
            }
            if (!await HashMatchesAsync(partial, hash, token))
                throw new InvalidDataException("更新包 SHA256 校验失败，下载内容可能不完整或已被篡改。");
            File.Move(partial, destination, overwrite: true);
            progress?.Report(new AppUpdateDownloadProgress(received, received));
            return destination;
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("更新下载连接超时。", ex);
        }
        finally { DeleteFile(partial); }
    }

    private static HttpRequestMessage NewRequest(Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
        return request;
    }

    private async Task<HttpResponseMessage> SendHeadersAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(RequestTimeout);
        try { return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token); }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        { throw new TimeoutException("更新下载连接超时。", ex); }
    }

    private static bool HasContentEncoding(HttpResponseMessage response) =>
        response.Content.Headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase));

    private static async Task<int> ReadAsync(Stream input, Memory<byte> buffer, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ReadTimeout);
        try { return await input.ReadAsync(buffer, timeout.Token); }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        { throw new TimeoutException("更新下载长时间没有收到数据。", ex); }
    }

    private static async Task<bool> HashMatchesAsync(string path, string hash, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, token)).Equals(hash, StringComparison.OrdinalIgnoreCase);
    }

    private static void DeleteFile(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    private static void DeleteDirectory(string path) { try { Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    private sealed record Probe(Uri Url, bool SupportsRanges, long? Length, TimeSpan Elapsed);
    private sealed record Segment(string Path, long Start, long End, long Existing);
    private sealed class RangeResponseException : IOException { }
}
