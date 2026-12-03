#if LIBZORA_SWIFT_UI && DEBUG
using System.Text.Json;
using Libzora.Core;
using static Libzora.iOSHead.IOSNativeJson;

namespace Libzora.iOSHead;

internal sealed partial class IOSNativeFrontend
{
    // Deterministic, in-memory UI fixture. Never contacts an account service,
    // writes a session or grants rights, and does not exist in release builds.
    private AccountRegistrationPending? _registrationPreviewPending;
    private AccountUser? _registrationPreviewUser;
    private string _registrationPreviewUsername = "";
    private string _registrationPreviewEmail = "";
    private AccountRegion _registrationPreviewRegion = AccountRegion.International;

    private bool TryRegistrationPreview(string command, JsonElement args, out object result)
    {
        result = null!;
        if (!Foundation.NSProcessInfo.ProcessInfo.Arguments.Contains("--libzora-test-registration")) return false;
        switch (command)
        {
            case "settings.account.get":
                result = PreviewStatus(); return true;
            case "settings.account.select":
                _registrationPreviewRegion = (AccountRegion)args.GetProperty("region").GetInt32();
                _registrationPreviewPending = null; _registrationPreviewUser = null;
                result = PreviewStatus(); return true;
            case "settings.account.register":
                _registrationPreviewUsername = Text(args, "username"); _registrationPreviewEmail = Text(args, "email");
                _registrationPreviewPending = new(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(15));
                result = _registrationPreviewPending; return true;
            case "settings.account.register.confirm":
                if (_registrationPreviewPending?.RegistrationId != Guid.Parse(Text(args, "registrationId")))
                    throw new InvalidOperationException(UiText.Get("注册验证已过期，请返回修改并重新注册。"));
                if (Text(args, "code") != "12345678")
                    throw new InvalidOperationException(UiText.Get("注册验证码不正确，请检查邮件中的 8 位验证码。"));
                _registrationPreviewUser = new(Guid.NewGuid(), _registrationPreviewUsername, _registrationPreviewEmail, true);
                _registrationPreviewPending = null; result = PreviewStatus(); return true;
            case "settings.account.register.resend":
                if (_registrationPreviewPending?.RegistrationId != Guid.Parse(Text(args, "registrationId")))
                    throw new InvalidOperationException(UiText.Get("注册验证已过期，请返回修改并重新注册。"));
                _registrationPreviewPending = _registrationPreviewPending with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15) };
                result = _registrationPreviewPending; return true;
        }
        return false;
    }

    private AccountStatus PreviewStatus() => new("http://127.0.0.1:5089", _registrationPreviewUser,
        _registrationPreviewUser is null ? null : DateTimeOffset.UtcNow.AddDays(1), _registrationPreviewRegion);
}
#endif
