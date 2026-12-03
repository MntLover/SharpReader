using System.Net;
using System.Net.Http.Json;
using Libzora.Core;

namespace Libzora.Infrastructure;

public sealed partial class AccountService
{
    // In memory only. A pending ID is bound to the exact endpoint and region
    // that received the credentials, never to a later default-server override.
    private PendingRegistrationScope? _pendingRegistration;
    private sealed record PendingRegistrationScope(AccountRegistrationPending Pending, string Endpoint,
        AccountRegion Region, string Email);

    public async Task<AccountRegistrationPending> BeginRegistrationAsync(string serverUrl, string username,
        string password, string email, string confirmPassword, CancellationToken cancellationToken = default)
    {
        var endpoint = AccountValidation.ServerUri(serverUrl).AbsoluteUri.TrimEnd('/');
        username = username.Trim(); email = email.Trim();
        if (!AccountValidation.IsUsername(username)) throw new ArgumentException("用户名需为 3–32 位字母、数字、点、下划线或连字符。");
        if (email.Length == 0) throw new ArgumentException("注册时必须填写邮箱。");
        if (!AccountValidation.IsEmail(email)) throw new ArgumentException("请输入有效的邮箱地址。");
        if (!AccountValidation.IsPassword(password)) throw new ArgumentException("密码需为 8–128 位，且不能全部为空格。");
        if (!AccountValidation.IsPassword(confirmPassword)) throw new ArgumentException("请输入确认登录密码。");
        if (password != confirmPassword) throw new ArgumentException("两次输入的密码不一致。");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await LoadAsync(cancellationToken);
            if (_session is not null) throw new InvalidOperationException("请先退出当前账号后再注册。");
            var device = await _identity.GetAsync(cancellationToken);
            using var request = Request(HttpMethod.Post, endpoint, "register");
            request.Content = JsonContent.Create(new AccountCredentials { Username = username, Email = email,
                Password = password, ConfirmPassword = confirmPassword, Region = _region,
                DeviceId = device.DeviceId, DeviceName = device.DeviceName, Platform = device.Platform },
                AccountJsonContext.Default.AccountCredentials);
            using var response = await SendAsync(request, cancellationToken);
            EnsureSuccess(response, register: true);
            // Do not accept a legacy server's immediate session response.
            if (response.StatusCode != HttpStatusCode.Accepted) throw new InvalidOperationException("账号服务返回了无效的响应。");
            var pending = await ReadAsync(response, AccountJsonContext.Default.AccountRegistrationPending, cancellationToken);
            ValidatePending(pending);
            _pendingRegistration = new(pending, endpoint, _region, email);
            return pending;
        }
        finally { _gate.Release(); }
    }

    public async Task<AccountStatus> ConfirmRegistrationAsync(Guid registrationId, string code,
        CancellationToken cancellationToken = default)
    {
        code = code.Trim();
        if (!AccountRegistrationProgress.IsCode(code)) throw new ArgumentException("请输入邮件中的 8 位验证码。");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await LoadAsync(cancellationToken);
            var scope = RegistrationScope(registrationId);
            using var request = Request(HttpMethod.Post, scope.Endpoint, "register/confirm");
            request.Content = JsonContent.Create(new AccountRegistrationConfirm { RegistrationId = registrationId, Code = code },
                AccountJsonContext.Default.AccountRegistrationConfirm);
            using var response = await SendAsync(request, cancellationToken);
            EnsureSuccess(response, register: true);
            var session = await ReadAsync(response, AccountJsonContext.Default.AccountSessionResponse, cancellationToken);
            if (session.Region != scope.Region) throw new InvalidOperationException("账号服务区域不匹配，请检查所选区域和服务地址。");
            if (session.User is null || session.User.Id == Guid.Empty || !AccountValidation.IsUsername(session.User.Username)
                || !session.User.EmailVerified || !string.Equals(session.User.Email, scope.Email, StringComparison.OrdinalIgnoreCase)
                || session.Token is not { Length: 43 }
                || !session.Token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
                || session.ExpiresAt <= _clock.GetUtcNow())
                throw new InvalidOperationException("账号服务返回了无效的会话。");
            await SetAsync(scope.Endpoint, session, CancellationToken.None);
            _pendingRegistration = null;
            return Status();
        }
        finally { _gate.Release(); }
    }

    public async Task<AccountRegistrationPending> ResendRegistrationAsync(Guid registrationId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await LoadAsync(cancellationToken);
            var scope = RegistrationScope(registrationId);
            using var request = Request(HttpMethod.Post, scope.Endpoint, "register/resend");
            request.Content = JsonContent.Create(new AccountRegistrationResend { RegistrationId = registrationId },
                AccountJsonContext.Default.AccountRegistrationResend);
            using var response = await SendAsync(request, cancellationToken);
            EnsureSuccess(response, register: true);
            var pending = await ReadAsync(response, AccountJsonContext.Default.AccountRegistrationPending, cancellationToken);
            ValidatePending(pending);
            if (pending.RegistrationId != registrationId) throw new InvalidOperationException("账号服务返回了无效的响应。");
            _pendingRegistration = scope with { Pending = pending };
            return pending;
        }
        finally { _gate.Release(); }
    }

    private PendingRegistrationScope RegistrationScope(Guid id)
    {
        if (_pendingRegistration is not { } scope || id == Guid.Empty || scope.Pending.RegistrationId != id || scope.Region != _region)
            throw new InvalidOperationException("注册验证已过期，请返回修改并重新注册。");
        return scope;
    }

    private void ValidatePending(AccountRegistrationPending pending)
    {
        if (pending.RegistrationId == Guid.Empty || pending.ExpiresAt <= _clock.GetUtcNow()
            || pending.ExpiresAt > _clock.GetUtcNow().AddHours(1))
            throw new InvalidOperationException("账号服务返回了无效的响应。");
    }
}
