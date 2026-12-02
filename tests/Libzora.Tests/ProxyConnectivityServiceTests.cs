using System.Net;
using System.Net.Sockets;
using System.Text;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Tests;

public sealed class ProxyConnectivityServiceTests
{
    [Fact]
    public async Task ProbeUsesHttpsAndAcceptsOnlyExpectedEmptyResponse()
    {
        using var client = new HttpClient(new ProbeHandler(HttpStatusCode.NoContent));
        await ProxyConnectivityService.CheckResponseAsync(client, CancellationToken.None);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.ProxyAuthenticationRequired)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task LoginPagesRedirectsAndProxyErrorsAreNotSuccess(HttpStatusCode status)
    {
        using var client = new HttpClient(new ProbeHandler(status));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            ProxyConnectivityService.CheckResponseAsync(client, CancellationToken.None));
        Assert.Equal(status, error.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("socks5://127.0.0.1:1080")]
    public async Task EmptyOrUnsupportedProxyNeverFallsBackToDirectAccess(string address) =>
        await Assert.ThrowsAsync<ArgumentException>(() => ProxyConnectivityService.CheckAsync(address, CancellationToken.None));

    [Fact]
    public async Task ProbeActuallyConnectsThroughConfiguredProxy()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var check = ProxyConnectivityService.CheckAsync($"127.0.0.1:{port}", timeout.Token);
        using var connection = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var firstLine = await reader.ReadLineAsync(timeout.Token);
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n"), timeout.Token);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => check);
        Assert.Equal("CONNECT www.gstatic.com:443 HTTP/1.1", firstLine);
    }

    private sealed class ProbeHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://www.gstatic.com/generate_204", request.RequestUri!.AbsoluteUri);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
