using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Libzora.Core;

namespace Libzora.TestFixtures;

/// <summary>A deterministic account reply fixture for exercising UI controls.</summary>
public sealed class AccountHttpHandler : HttpMessageHandler
{
    public const string TestPassword = "fictional-ui-password";
    private readonly Dictionary<AccountRegion, FixtureSession> _sessions = new()
    { [AccountRegion.China] = new(), [AccountRegion.International] = new() };
    private readonly DateTimeOffset _expiry = DateTimeOffset.UtcNow.AddDays(30);
    public int CredentialRequests { get; private set; }
    public int ConfirmRequests { get; private set; }
    public int ResendRequests { get; private set; }
    public const string RegistrationCode = "12345678";
    public string? NextRegistrationError { get; set; }
    public bool ReturnLegacyRegistrationSession { get; set; }
    public string? LastRegistrationAction { get; private set; }
    public string? LastRegistrationHost { get; private set; }
    public Func<AccountSessionResponse, AccountSessionResponse>? TransformRegistrationSession { get; set; }
    public int RequestCount { get; private set; }
    public bool Revoked { get; private set; }
    public AccountRegion LastRequestRegion { get; private set; }
    public IReadOnlyDictionary<string, string>? LastFeedbackFields { get; private set; }
    public int LastFeedbackImageCount { get; private set; }
    public string? LastFeedbackLog { get; private set; }
    public bool FailNextFeedback { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        RequestCount++;
        var region = request.Headers.GetValues("X-Libzora-Region").Single() == "international" ? AccountRegion.International : AccountRegion.China;
        LastRequestRegion = region;
        var session = _sessions[region];
        if (request.RequestUri!.AbsolutePath == "/api/v1/feedback")
        {
            if (request.Headers.Authorization?.Parameter != session.Token) return new(HttpStatusCode.Unauthorized);
            if (request.Method == HttpMethod.Get)
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(Array.Empty<FeedbackItem>(), AccountJsonContext.Default.FeedbackItemArray)
                };
            if (request.Method != HttpMethod.Post || request.Content is not MultipartFormDataContent form)
                return new(HttpStatusCode.BadRequest);
            var fields = new Dictionary<string, string>();
            var images = 0;
            string? softwareLog = null;
            foreach (var part in form)
            {
                var name = part.Headers.ContentDisposition?.Name?.Trim('"');
                if (name == "attachments") { images++; continue; }
                if (name == "softwareLog")
                {
                    softwareLog = await part.ReadAsStringAsync(token);
                    continue;
                }
                if (name is not null) fields[name] = await part.ReadAsStringAsync(token);
            }
            LastFeedbackFields = fields;
            LastFeedbackImageCount = images;
            LastFeedbackLog = softwareLog;
            if (!Guid.TryParse(fields.GetValueOrDefault("requestId"), out _)
                || !FeedbackTypes.IsValid(fields.GetValueOrDefault("type")))
                return new(HttpStatusCode.BadRequest);
            if (FailNextFeedback)
            {
                FailNextFeedback = false;
                return new(HttpStatusCode.InternalServerError);
            }
            return new(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(
                    new FeedbackReceipt(Guid.NewGuid(), 7, FeedbackStatuses.Pending, DateTimeOffset.UtcNow),
                    AccountJsonContext.Default.FeedbackReceipt)
            };
        }
        var path = request.RequestUri.AbsolutePath;
        if (path is "/api/accounts/register/confirm" or "/api/accounts/register/resend")
        {
            LastRegistrationAction = path;
            LastRegistrationHost = request.RequestUri.Host;
            if (path.EndsWith("confirm")) ConfirmRequests++; else ResendRequests++;
            if (NextRegistrationError is { } error) { NextRegistrationError = null; return RegistrationError(error); }
            if (path.EndsWith("confirm"))
            {
                var confirm = await request.Content!.ReadFromJsonAsync(AccountJsonContext.Default.AccountRegistrationConfirm, token);
                if (confirm!.RegistrationId != session.Pending?.RegistrationId) return RegistrationError("registration_expired");
                if (confirm.Code != RegistrationCode) return RegistrationError("invalid_registration_code");
                session.User = session.User with { Email = session.PendingEmail, EmailVerified = true };
                session.Pending = null;
                session.Revoked = false;
                var confirmedSession = new AccountSessionResponse { User = session.User, Token = session.Token, ExpiresAt = _expiry, Region = region };
                return new(HttpStatusCode.Created) { Content = JsonContent.Create(TransformRegistrationSession?.Invoke(confirmedSession) ?? confirmedSession,
                    AccountJsonContext.Default.AccountSessionResponse) };
            }
            var resend = await request.Content!.ReadFromJsonAsync(AccountJsonContext.Default.AccountRegistrationResend, token);
            if (resend!.RegistrationId != session.Pending?.RegistrationId) return RegistrationError("registration_expired");
            session.Pending = session.Pending with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15) };
            return new(HttpStatusCode.Accepted) { Content = JsonContent.Create(session.Pending, AccountJsonContext.Default.AccountRegistrationPending) };
        }
        var action = request.RequestUri.Segments.Last();
        if (action is "register" or "login")
        {
            CredentialRequests++;
            var credentials = await request.Content!.ReadFromJsonAsync(AccountJsonContext.Default.AccountCredentials, token);
            if (credentials!.Region != region) return new(HttpStatusCode.Forbidden);
            if (action == "register" && (!AccountValidation.IsEmail(credentials.Email) || credentials.Password != credentials.ConfirmPassword))
                return new(HttpStatusCode.BadRequest);
            if (!(credentials.Username.Equals(session.User.Username, StringComparison.OrdinalIgnoreCase)
                || session.User.Email is { } email && credentials.Username.Equals(email, StringComparison.OrdinalIgnoreCase)) || credentials.Password != TestPassword)
                return new(HttpStatusCode.Unauthorized);
            if (action == "register")
            {
                LastRegistrationAction = path;
                LastRegistrationHost = request.RequestUri.Host;
                if (NextRegistrationError is { } error) { NextRegistrationError = null; return RegistrationError(error); }
                if (!ReturnLegacyRegistrationSession)
                {
                    session.Pending = new(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(15));
                    session.PendingEmail = credentials.Email;
                    return new(HttpStatusCode.Accepted) { Content = JsonContent.Create(session.Pending, AccountJsonContext.Default.AccountRegistrationPending) };
                }
                session.User = session.User with { Email = credentials.Email };
            }
            Revoked = false;
            session.Revoked = false;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new AccountSessionResponse
                { User = session.User, Token = session.Token, ExpiresAt = _expiry, Region = region }, AccountJsonContext.Default.AccountSessionResponse) };
        }
        if (request.Headers.Authorization?.Parameter != session.Token) return new(HttpStatusCode.Unauthorized);
        if (action == "logout") { Revoked = true; session.Revoked = true; return new(HttpStatusCode.NoContent); }
        if (action == "session") return session.Revoked ? new(HttpStatusCode.Unauthorized)
            : new(HttpStatusCode.OK) { Content = JsonContent.Create(new AccountSessionInfo(session.User, _expiry, region), AccountJsonContext.Default.AccountSessionInfo) };
        return new(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage RegistrationError(string code)
    {
        var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
        response.Headers.Add("X-Libzora-Error", code);
        return response;
    }

    private sealed class FixtureSession
    {
        public AccountRegistrationPending? Pending { get; set; }
        public string? PendingEmail { get; set; }
        public AccountUser User { get; set; } = new(Guid.NewGuid(), "test_reader");
        public string Token { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        public bool Revoked { get; set; }
    }
}
