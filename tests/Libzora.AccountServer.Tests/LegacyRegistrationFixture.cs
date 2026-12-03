using System.Net.Http.Json;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.AccountServer.Tests;

internal static class LegacyRegistrationFixture
{
    // These tests host the repository's legacy SQLite protocol fixture, not
    // the new public account server. Provision it explicitly in test code;
    // production AccountService must never accept immediate registration.
    public static async Task<AccountStatus> RegisterFixtureAsync(this AccountService accounts, string serverUrl,
        string username, string password, string email, string confirmPassword)
    {
        var device = await accounts.GetDeviceAsync();
        var region = (await accounts.GetStatusAsync()).Region;
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(AccountValidation.ServerUri(serverUrl), "api/accounts/register"));
        request.Headers.Add("X-Libzora-Region", AccountRegions.Slug(region));
        request.Content = JsonContent.Create(new AccountCredentials
        {
            Region = region, Username = username, Email = email, Password = password, ConfirmPassword = confirmPassword,
            DeviceId = device.DeviceId, DeviceName = device.DeviceName, Platform = device.Platform
        }, AccountJsonContext.Default.AccountCredentials);
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await accounts.SignInAsync(serverUrl, username, password);
    }
}
