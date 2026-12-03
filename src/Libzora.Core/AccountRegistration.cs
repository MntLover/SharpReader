namespace Libzora.Core;

/// <summary>Anonymous pending registration, not an account or a session.</summary>
public sealed record AccountRegistrationPending(Guid RegistrationId, DateTimeOffset ExpiresAt);

// A code is secret-bearing: do not use a record whose ToString exposes it.
public sealed class AccountRegistrationConfirm
{
    public Guid RegistrationId { get; init; }
    public string Code { get; init; } = "";
}

public sealed class AccountRegistrationResend
{
    public Guid RegistrationId { get; init; }
}

/// <summary>Transient UI state; never persists credentials or crosses an account region.</summary>
public sealed class AccountRegistrationProgress
{
    public AccountRegistrationPending? Pending { get; private set; }
    public DateTimeOffset ResendAt { get; private set; }
    public void Update(AccountRegistrationPending pending, DateTimeOffset now)
    {
        Pending = pending;
        ResendAt = now.AddSeconds(60);
    }
    public void Clear() { Pending = null; ResendAt = default; }
    public bool IsExpired(DateTimeOffset now) => Pending is null || Pending.ExpiresAt <= now;
    public int RemainingSeconds(DateTimeOffset now) => Pending is null ? 0 : Seconds(Pending.ExpiresAt, now);
    public int ResendSeconds(DateTimeOffset now) => Seconds(ResendAt, now);
    public static bool IsCode(string? code) => code is { Length: 8 } && code.All(char.IsAsciiDigit);
    private static int Seconds(DateTimeOffset until, DateTimeOffset now) =>
        (int)Math.Clamp(Math.Ceiling((until - now).TotalSeconds), 0, int.MaxValue);
}
