namespace Studio.Portal.Domain;

/// <summary>
/// Valores de la política de seguridad. La política base de plataforma se valida contra <see cref="Limits"/>;
/// la de un tenant solo puede reforzar la base (nunca relajarla).
/// </summary>
public sealed record SecurityPolicySettings
{
    public int PasswordMinLength { get; init; } = 15;
    public int PasswordMaxLength { get; init; } = 128;
    public bool CheckBreachedPasswords { get; init; } = true;
    public int MaxFailedAttempts { get; init; } = 5;
    public int FailureWindowMinutes { get; init; } = 15;
    public int LockoutMinutes { get; init; } = 15;
    public bool MfaRequiredForAdmins { get; init; } = true;
    public bool MfaRequiredForAll { get; init; }
    public int IdleTimeoutMinutes { get; init; } = 30;
    public int AbsoluteTimeoutHours { get; init; } = 8;
    public int MaxConcurrentSessions { get; init; } = 5;
    public int RecoveryTokenMinutes { get; init; } = 15;
    public int RecoveryRequestsPerHour { get; init; } = 3;
    public bool AllowLocalAccounts { get; init; } = true;
    public bool AllowSocialLogin { get; init; } = true;
    public int ReauthenticationMinutes { get; init; } = 5;

    public static readonly SecurityPolicySettings Default = new();

    /// <summary>Límites seguros de producto: ni siquiera la plataforma puede salir de ellos.</summary>
    public static class Limits
    {
        public const int PasswordMinLengthFloor = 15;
        public const int PasswordMinLengthCeiling = 64;
        public const int PasswordMaxLengthFloor = 64;
        public const int PasswordMaxLengthCeiling = 128;
        public const int MaxFailedAttemptsFloor = 3;
        public const int MaxFailedAttemptsCeiling = 10;
        public const int LockoutMinutesFloor = 15;
        public const int LockoutMinutesCeiling = 1440;
        public const int IdleFloor = 5;
        public const int IdleCeiling = 30;
        public const int AbsoluteFloor = 1;
        public const int AbsoluteCeiling = 8;
        public const int SessionsFloor = 1;
        public const int SessionsCeiling = 20;
        public const int RecoveryFloor = 5;
        public const int RecoveryCeiling = 15;
    }

    public IReadOnlyList<string> ValidateLimits()
    {
        var errors = new List<string>();
        Range(errors, nameof(PasswordMinLength), PasswordMinLength, Limits.PasswordMinLengthFloor, Limits.PasswordMinLengthCeiling);
        Range(errors, nameof(PasswordMaxLength), PasswordMaxLength, Limits.PasswordMaxLengthFloor, Limits.PasswordMaxLengthCeiling);
        Range(errors, nameof(MaxFailedAttempts), MaxFailedAttempts, Limits.MaxFailedAttemptsFloor, Limits.MaxFailedAttemptsCeiling);
        Range(errors, nameof(FailureWindowMinutes), FailureWindowMinutes, 5, 60);
        Range(errors, nameof(LockoutMinutes), LockoutMinutes, Limits.LockoutMinutesFloor, Limits.LockoutMinutesCeiling);
        Range(errors, nameof(IdleTimeoutMinutes), IdleTimeoutMinutes, Limits.IdleFloor, Limits.IdleCeiling);
        Range(errors, nameof(AbsoluteTimeoutHours), AbsoluteTimeoutHours, Limits.AbsoluteFloor, Limits.AbsoluteCeiling);
        Range(errors, nameof(MaxConcurrentSessions), MaxConcurrentSessions, Limits.SessionsFloor, Limits.SessionsCeiling);
        Range(errors, nameof(RecoveryTokenMinutes), RecoveryTokenMinutes, Limits.RecoveryFloor, Limits.RecoveryCeiling);
        Range(errors, nameof(RecoveryRequestsPerHour), RecoveryRequestsPerHour, 1, 10);
        Range(errors, nameof(ReauthenticationMinutes), ReauthenticationMinutes, 1, 15);
        if (PasswordMinLength > PasswordMaxLength) errors.Add("PasswordMinLength no puede superar PasswordMaxLength.");
        if (!MfaRequiredForAdmins) errors.Add("MfaRequiredForAdmins es obligatorio y no puede desactivarse.");
        return errors;
    }

    /// <summary>Errores si esta política (de tenant) relaja algún mínimo de la base.</summary>
    public IReadOnlyList<string> ValidateOnlyStrengthens(SecurityPolicySettings baseline)
    {
        var errors = new List<string>(ValidateLimits());
        if (PasswordMinLength < baseline.PasswordMinLength) errors.Add($"PasswordMinLength no puede ser menor que la base ({baseline.PasswordMinLength}).");
        if (PasswordMaxLength > baseline.PasswordMaxLength) errors.Add($"PasswordMaxLength no puede superar la base ({baseline.PasswordMaxLength}).");
        if (baseline.CheckBreachedPasswords && !CheckBreachedPasswords) errors.Add("No se puede desactivar la verificación de contraseñas comprometidas exigida por la base.");
        if (MaxFailedAttempts > baseline.MaxFailedAttempts) errors.Add($"MaxFailedAttempts no puede superar la base ({baseline.MaxFailedAttempts}).");
        if (FailureWindowMinutes < baseline.FailureWindowMinutes) errors.Add($"FailureWindowMinutes no puede ser menor que la base ({baseline.FailureWindowMinutes}).");
        if (LockoutMinutes < baseline.LockoutMinutes) errors.Add($"LockoutMinutes no puede ser menor que la base ({baseline.LockoutMinutes}).");
        if (baseline.MfaRequiredForAll && !MfaRequiredForAll) errors.Add("La base exige MFA para todos.");
        if (IdleTimeoutMinutes > baseline.IdleTimeoutMinutes) errors.Add($"IdleTimeoutMinutes no puede superar la base ({baseline.IdleTimeoutMinutes}).");
        if (AbsoluteTimeoutHours > baseline.AbsoluteTimeoutHours) errors.Add($"AbsoluteTimeoutHours no puede superar la base ({baseline.AbsoluteTimeoutHours}).");
        if (MaxConcurrentSessions > baseline.MaxConcurrentSessions) errors.Add($"MaxConcurrentSessions no puede superar la base ({baseline.MaxConcurrentSessions}).");
        if (RecoveryTokenMinutes > baseline.RecoveryTokenMinutes) errors.Add($"RecoveryTokenMinutes no puede superar la base ({baseline.RecoveryTokenMinutes}).");
        if (RecoveryRequestsPerHour > baseline.RecoveryRequestsPerHour) errors.Add($"RecoveryRequestsPerHour no puede superar la base ({baseline.RecoveryRequestsPerHour}).");
        if (ReauthenticationMinutes > baseline.ReauthenticationMinutes) errors.Add($"ReauthenticationMinutes no puede superar la base ({baseline.ReauthenticationMinutes}).");
        if (!baseline.AllowLocalAccounts && AllowLocalAccounts) errors.Add("La base no permite cuentas locales.");
        if (!baseline.AllowSocialLogin && AllowSocialLogin) errors.Add("La base no permite acceso social.");
        return errors;
    }

    /// <summary>Política efectiva: toma siempre el valor más estricto entre base y tenant.</summary>
    public static SecurityPolicySettings Effective(SecurityPolicySettings baseline, SecurityPolicySettings? tenant)
    {
        if (tenant is null) return baseline;
        return new SecurityPolicySettings
        {
            PasswordMinLength = Math.Max(baseline.PasswordMinLength, tenant.PasswordMinLength),
            PasswordMaxLength = Math.Min(baseline.PasswordMaxLength, tenant.PasswordMaxLength),
            CheckBreachedPasswords = baseline.CheckBreachedPasswords || tenant.CheckBreachedPasswords,
            MaxFailedAttempts = Math.Min(baseline.MaxFailedAttempts, tenant.MaxFailedAttempts),
            FailureWindowMinutes = Math.Max(baseline.FailureWindowMinutes, tenant.FailureWindowMinutes),
            LockoutMinutes = Math.Max(baseline.LockoutMinutes, tenant.LockoutMinutes),
            MfaRequiredForAdmins = true,
            MfaRequiredForAll = baseline.MfaRequiredForAll || tenant.MfaRequiredForAll,
            IdleTimeoutMinutes = Math.Min(baseline.IdleTimeoutMinutes, tenant.IdleTimeoutMinutes),
            AbsoluteTimeoutHours = Math.Min(baseline.AbsoluteTimeoutHours, tenant.AbsoluteTimeoutHours),
            MaxConcurrentSessions = Math.Min(baseline.MaxConcurrentSessions, tenant.MaxConcurrentSessions),
            RecoveryTokenMinutes = Math.Min(baseline.RecoveryTokenMinutes, tenant.RecoveryTokenMinutes),
            RecoveryRequestsPerHour = Math.Min(baseline.RecoveryRequestsPerHour, tenant.RecoveryRequestsPerHour),
            AllowLocalAccounts = baseline.AllowLocalAccounts && tenant.AllowLocalAccounts,
            AllowSocialLogin = baseline.AllowSocialLogin && tenant.AllowSocialLogin,
            ReauthenticationMinutes = Math.Min(baseline.ReauthenticationMinutes, tenant.ReauthenticationMinutes),
        };
    }

    private static void Range(List<string> errors, string name, int value, int min, int max)
    {
        if (value < min || value > max) errors.Add($"{name} debe estar entre {min} y {max}.");
    }
}

/// <summary>Versión inmutable de una política. TenantId nulo = política base de plataforma.</summary>
public sealed class SecurityPolicyVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public int Version { get; set; }
    public required SecurityPolicySettings Settings { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required string Reason { get; set; }
    public int? RestoredFromVersion { get; set; }
}
