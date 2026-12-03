using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.TestFixtures;

namespace Libzora.Tests;

public sealed class AccountRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "libzora-registration-" + Guid.NewGuid().ToString("N"));
    private readonly AccountHttpHandler _handler = new();
    private readonly HttpClient _http;
    private readonly AccountService _service;
    private readonly AppPaths _paths;
    public AccountRegistrationTests()
    {
        _http = new(_handler); _paths = new(_root);
        _service = new(_paths, new Protector(), _http);
    }
    private Task<AccountRegistrationPending> Begin() => _service.BeginRegistrationAsync("https://accounts.example.test",
        "test_reader", AccountHttpHandler.TestPassword, "reader@example.invalid", AccountHttpHandler.TestPassword);

    [Fact]
    public async Task BeginAndResendNeverSignInOrPersistASession_OnlyConfirmDoes()
    {
        var pending = await Begin();
        Assert.NotEqual(Guid.Empty, pending.RegistrationId);
        Assert.False((await _service.GetStatusAsync()).IsLoggedIn);
        using (var restored = new AccountService(_paths, new Protector(), _http))
            Assert.False((await restored.GetStatusAsync()).IsLoggedIn);
        var renewed = await _service.ResendRegistrationAsync(pending.RegistrationId);
        Assert.Equal(pending.RegistrationId, renewed.RegistrationId);
        Assert.False((await _service.GetStatusAsync()).IsLoggedIn);
        var account = await _service.ConfirmRegistrationAsync(pending.RegistrationId, AccountHttpHandler.RegistrationCode);
        Assert.True(account.IsLoggedIn);
        Assert.True(account.User!.EmailVerified);
        Assert.Equal("https://accounts.example.test", account.ServerUrl);
        using var reloaded = new AccountService(_paths, new Protector(), _http);
        Assert.True((await reloaded.GetStatusAsync()).IsLoggedIn);
        Assert.Equal(1, _handler.ConfirmRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnverifiedOrMalformedConfirmedSessionCannotBePersisted(bool malformedToken)
    {
        var pending = await Begin();
        _handler.TransformRegistrationSession = session => new AccountSessionResponse
        {
            User = session.User with { EmailVerified = malformedToken }, Region = session.Region,
            Token = malformedToken ? "not-a-session-token" : session.Token, ExpiresAt = session.ExpiresAt
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ConfirmRegistrationAsync(pending.RegistrationId, AccountHttpHandler.RegistrationCode));
        Assert.False((await _service.GetStatusAsync()).IsLoggedIn);
        using var restored = new AccountService(_paths, new Protector(), _http);
        Assert.False((await restored.GetStatusAsync()).IsLoggedIn);
    }

    [Fact]
    public async Task PendingUsesItsOriginalEndpointEvenWhenTheDefaultChanges()
    {
        var endpoint = "https://first.example.test";
        using var service = new AccountService(_paths, new Protector(), _http, defaultServerUrl: _ => endpoint);
        var pending = await service.BeginRegistrationAsync((await service.GetStatusAsync()).ServerUrl, "test_reader",
            AccountHttpHandler.TestPassword, "reader@example.invalid", AccountHttpHandler.TestPassword);
        endpoint = "https://second.example.test";
        Assert.Equal(endpoint, (await service.GetStatusAsync()).ServerUrl);
        await service.ConfirmRegistrationAsync(pending.RegistrationId, AccountHttpHandler.RegistrationCode);
        Assert.Equal("first.example.test", _handler.LastRegistrationHost);
    }

    [Fact]
    public async Task WrongCodeCannotSignIn_ThenCorrectCodeCan()
    {
        var pending = await Begin();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ConfirmRegistrationAsync(pending.RegistrationId, "00000000"));
        Assert.Contains("注册验证码不正确", error.Message);
        Assert.False((await _service.GetStatusAsync()).IsLoggedIn);
        Assert.True((await _service.ConfirmRegistrationAsync(pending.RegistrationId, AccountHttpHandler.RegistrationCode)).IsLoggedIn);
    }

    [Theory]
    [InlineData("invalid_registration_code", "注册验证码不正确")]
    [InlineData("registration_expired", "注册验证已过期")]
    [InlineData("email_rate_limited", "等待冷却")]
    [InlineData("registration_pending_limit", "待验证的注册过多")]
    [InlineData("registration_already_completed", "注册已完成")]
    public async Task RegistrationErrorsUseTheCode_NotTheStatus(string code, string message)
    {
        var pending = await Begin(); _handler.NextRegistrationError = code;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ConfirmRegistrationAsync(pending.RegistrationId, AccountHttpHandler.RegistrationCode));
        Assert.Contains(message, error.Message);
        Assert.False((await _service.GetStatusAsync()).IsLoggedIn);
    }

    [Fact]
    public async Task RegionSwitchDropsPending_AndDoesNotSendItsIdToAnotherRegion()
    {
        var pending = await Begin();
        await _service.SelectRegionAsync(AccountRegion.International);
        var count = _handler.RequestCount;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ConfirmRegistrationAsync(pending.RegistrationId, AccountHttpHandler.RegistrationCode));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ResendRegistrationAsync(pending.RegistrationId));
        Assert.Equal(count, _handler.RequestCount);
    }

    [Fact]
    public async Task LegacyImmediateRegistrationReplyAndApiFailClosed()
    {
        _handler.ReturnLegacyRegistrationSession = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Begin());
        Assert.False((await _service.GetStatusAsync()).IsLoggedIn);
        var count = _handler.RequestCount;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SignInAsync("https://accounts.example.test", "test_reader", AccountHttpHandler.TestPassword,
            register: true, email: "reader@example.invalid", confirmPassword: AccountHttpHandler.TestPassword));
        Assert.Equal(count, _handler.RequestCount);
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("１２３４５６７８")]
    [InlineData("1234567a")]
    public async Task EightAsciiDigitsAreRequiredBeforeAnyConfirmRequest(string code)
    {
        var pending = await Begin();
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ConfirmRegistrationAsync(pending.RegistrationId, code));
        Assert.Equal(0, _handler.ConfirmRequests);
    }

    [Fact]
    public void ProgressHandlesCooldownExpiryAndReturnWithoutCredentials()
    {
        var now = DateTimeOffset.UtcNow;
        var progress = new AccountRegistrationProgress();
        progress.Update(new(Guid.NewGuid(), now.AddMinutes(15)), now);
        Assert.Equal(60, progress.ResendSeconds(now));
        Assert.Equal(1, progress.ResendSeconds(now.AddSeconds(59)));
        Assert.Equal(0, progress.ResendSeconds(now.AddSeconds(60)));
        Assert.Equal(900, progress.RemainingSeconds(now));
        Assert.True(progress.IsExpired(now.AddMinutes(15)));
        progress.Clear(); Assert.Null(progress.Pending);
    }

    public void Dispose() { _service.Dispose(); _http.Dispose(); if (Directory.Exists(_root)) Directory.Delete(_root, true); }
    private sealed class Protector : ISecretProtector
    { public byte[] Protect(byte[] data) => data; public byte[] Unprotect(byte[] data) => data; }
}
