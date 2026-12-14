namespace Studio.Portal.Domain;

/// <summary>Sesión web del portal (backend for frontend). La cookie solo lleva un identificador aleatorio; aquí se guarda su hash.</summary>
public sealed class PortalSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string TokenHash { get; set; }
    public Guid UserId { get; set; }
    public Guid? ActiveTenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset AbsoluteExpiresAt { get; set; }
    public int IdleTimeoutMinutes { get; set; }
    public DateTimeOffset AuthenticatedAt { get; set; }
    public DateTimeOffset? ReauthenticatedAt { get; set; }
    /// <summary>Métodos usados: pwd, otp, rec (código de recuperación), fed (federado).</summary>
    public required string AuthMethods { get; set; }
    public Guid UserSecurityStamp { get; set; }
    /// <summary>La política exige MFA a este usuario: sin segundo factor la sesión solo permite inscribirlo.</summary>
    public bool MfaRequired { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }

    public bool HasMfa => AuthMethods.Split(' ').Any(m => m is "otp" or "rec" or "mfa");

    /// <summary>Sesión completa: no le falta un segundo factor exigido.</summary>
    public bool IsFullyAuthenticated => !MfaRequired || HasMfa;

    public bool IsActive(DateTimeOffset now) =>
        RevokedAt is null && now < AbsoluteExpiresAt && now < LastSeenAt.AddMinutes(IdleTimeoutMinutes);
}

public enum OneTimeTokenPurpose { PasswordReset = 1, Invitation = 2, Bootstrap = 3, MfaChallenge = 4, ExternalLogin = 5 }

/// <summary>Token de un solo uso (recuperación, invitación, instalación, desafío MFA). Solo se guarda su hash.</summary>
public sealed class OneTimeToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public OneTimeTokenPurpose Purpose { get; set; }
    public required string TokenHash { get; set; }
    public Guid? UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string? Email { get; set; }
    public string? PayloadJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public int Attempts { get; set; }
}

public sealed class MfaRecoveryCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string CodeHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>Contador de fallos compartido entre instancias (persistido en la base).</summary>
public sealed class LoginThrottle
{
    public required string Key { get; set; }
    public int Failures { get; set; }
    public DateTimeOffset WindowStartedAt { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset LastFailureAt { get; set; }
    public uint RowVersion { get; set; }
}
