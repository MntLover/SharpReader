using System.Net;

namespace Libzora.Infrastructure;

/// <summary>Checks HTTPS access through the same HTTP/HTTPS proxy used by downloads and translation.</summary>
public static class ProxyConnectivityService
{
    public static async Task CheckAsync(string address, CancellationToken cancellationToken)
    {
        var normalized = TranslationProxy.NormalizeAddress(address);
        if (normalized.Length == 0) throw new ArgumentException("A proxy address is required.", nameof(address));
        using var handler = TranslationProxy.CreateHandler(normalized);
        // A redirect to a login/error page must not be mistaken for a working proxy.
        handler.AllowAutoRedirect = false;
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        await CheckResponseAsync(client, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task CheckResponseAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.gstatic.com/generate_204");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NoContent)
            throw new HttpRequestException("The proxy connectivity check did not return the expected response.",
                null, response.StatusCode);
    }
}
