using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Security;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public enum LoginOutcome { Success, MfaRequired, Failed, Locked }

public sealed record LoginResult(LoginOutcome Outcome, string? SessionToken = null, string? ChallengeToken = null, bool MfaEnrollmentRequired = false);

public sealed class AuthOptions
{
    /// <summary>Demora progresiva tras fallos consecutivos (se desactiva solo en pruebas).</summary>
    public bool ProgressiveDelay { get; set; } = true;
    public int MfaChallengeMinutes { get; set; } = 5;
    public int MfaChallengeAttempts { get; set; } = 5;
    public int InvitationDays { get; set; } = 7;
    public int BootstrapHours { get; set; } = 24;
    public string TotpIssuer { get; set; } = "Studio Portal";
}

/// <summary>Autenticación local: contraseña, MFA, recuperación, invitaciones, instalación y cambio de tenant.</summary>
public sealed class AuthService(
    IPortalDb db,
    PasswordHashing hashing,
    PasswordPolicy passwordPolicy,
    PolicyService policies,
    ThrottleService throttle,
    SessionService sessions,
    AccessService access,
    IAuditLog audit,
    IEmailSender email,
    ISecretProtector secrets,
    IRequestInfo request,
    Microsoft.Extensions.Options.IOptions<AuthOptions> options,
    Microsoft.Extensions.Options.IOptions<PortalOptions> portal,
    TimeProvider time)
{
    public const string MfaPurpose = "Studio.Portal.Mfa.v1";
    private const string GenericFailure = "Correo o contraseña incorrectos.";

    public async Task<LoginResult> LoginAsync(string emailInput, string password, string? tenantKey, CancellationToken cancellationToken)
    {
        var normalized = PortalUser.NormalizeEmail(emailInput ?? "");
        var keys = ThrottleKeys.For(normalized, request.IpAddress, tenantKey is null ? null : Tenant.NormalizeKey(tenantKey));
        var baseline = await policies.BaselineAsync(cancellationToken);

        if (await throttle.LockedUntilAsync(keys, cancellationToken) is not null)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.LoginLocked, AuditOutcome.Denied, ActorLabel: normalized, ActorType: ActorType.Anonymous), cancellationToken);
            return new LoginResult(LoginOutcome.Locked);
        }

        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == normalized, cancellationToken);
        if (user is null || password is null || password.Length > SecurityPolicySettings.Limits.PasswordMaxLengthCeiling * 4)
        {
            hashing.VerifyDummy(password ?? "");
            return await FailAsync(keys, baseline, null, normalized, "Credenciales inválidas", cancellationToken);
        }

        var policy = await policies.StrictestForUserAsync(user.Id, cancellationToken);
        var verification = hashing.Verify(user, password);
        if (verification == PasswordVerificationResult.Failed || user.Status != UserStatus.Active)
        {
            return await FailAsync(keys, policy, user.Id, normalized, user.Status != UserStatus.Active ? "Usuario deshabilitado" : "Credenciales inválidas", cancellationToken);
        }
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hashing.Hash(user, password);
        }
        await throttle.ResetAccountAsync(keys.Account, cancellationToken);

        var mfaRequired = policy.MfaRequiredForAll || await access.IsAdministratorAnywhereAsync(user.Id, cancellationToken);
        if (user.MfaEnabled)
        {
            var challenge = Tokens.New();
            var now = time.GetUtcNow();
            db.OneTimeTokens.Add(new OneTimeToken
            {
                Purpose = OneTimeTokenPurpose.MfaChallenge,
                TokenHash = Tokens.Hash(challenge),
                UserId = user.Id,
                PayloadJson = JsonSerializer.Serialize(new ChallengePayload(tenantKey, mfaRequired)),
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(options.Value.MfaChallengeMinutes)
            });
            await db.SaveChangesAsync(cancellationToken);
            return new LoginResult(LoginOutcome.MfaRequired, ChallengeToken: challenge);
        }

        return await CompleteLoginAsync(user, "pwd", mfaRequired, tenantKey, cancellationToken);
    }

    public async Task<LoginResult> VerifyMfaAsync(string challengeToken, string? code, string? recoveryCode, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var hash = Tokens.Hash(challengeToken ?? "");
        var challenge = await db.OneTimeTokens.SingleOrDefaultAsync(x => x.TokenHash == hash && x.Purpose == OneTimeTokenPurpose.MfaChallenge, cancellationToken);
        if (challenge is null || challenge.ConsumedAt is not null || challenge.ExpiresAt <= now || challenge.Attempts >= options.Value.MfaChallengeAttempts || challenge.UserId is null)
            return new LoginResult(LoginOutcome.Failed);

        var user = await db.Users.SingleAsync(x => x.Id == challenge.UserId, cancellationToken);
        var payload = JsonSerializer.Deserialize<ChallengePayload>(challenge.PayloadJson ?? "{}") ?? new ChallengePayload(null, true);
        var method = await VerifySecondFactorAsync(user, code, recoveryCode, cancellationToken);
        if (method is null)
        {
            challenge.Attempts++;
            await db.SaveChangesAsync(cancellationToken);
            await audit.WriteAsync(new AuditRecord(AuditActions.MfaFailed, AuditOutcome.Failure, ActorUserId: user.Id, ActorLabel: user.Email), cancellationToken);
            var policy = await policies.StrictestForUserAsync(user.Id, cancellationToken);
            await throttle.RegisterFailureAsync(ThrottleKeys.For(user.Email, request.IpAddress, null), policy, cancellationToken);
            return new LoginResult(LoginOutcome.Failed);
        }

        challenge.ConsumedAt = now;
        return await CompleteLoginAsync(user, "pwd " + method, payload.MfaRequired, payload.TenantKey, cancellationToken);
    }

    /// <summary>Crea la sesión de un usuario ya autenticado (local o federado).</summary>
    public async Task<LoginResult> CompleteLoginAsync(PortalUser user, string methods, bool mfaRequired, string? tenantKey, CancellationToken cancellationToken)
    {
        var tenantId = await ChooseInitialTenantAsync(user, tenantKey, methods, cancellationToken);
        var (session, token) = await sessions.CreateAsync(user, methods, mfaRequired, tenantId, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.LoginSucceeded, AuditOutcome.Success, tenantId, user.Id, user.Email,
            ResourceType: "session", ResourceId: session.Id.ToString(), Details: new Dictionary<string, object?> { ["methods"] = methods }), cancellationToken);
        return new LoginResult(LoginOutcome.Success, SessionToken: token, MfaEnrollmentRequired: mfaRequired && !session.HasMfa);
    }

    public async Task<string?> VerifySecondFactorAsync(PortalUser user, string? code, string? recoveryCode, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(code) && user.MfaEnabled && user.MfaSecretProtected is not null)
        {
            var secret = Base32.Decode(secrets.Unprotect(MfaPurpose, user.MfaSecretProtected));
            var step = Totp.Verify(secret, code, now, user.MfaLastUsedStep);
            if (step is null) return null;
            user.MfaLastUsedStep = step;
            await db.SaveChangesAsync(cancellationToken);
            return "otp";
        }
        if (!string.IsNullOrWhiteSpace(recoveryCode) && user.MfaEnabled)
        {
            var hash = Tokens.Hash(Tokens.NormalizeRecoveryCode(recoveryCode));
            var stored = await db.MfaRecoveryCodes.SingleOrDefaultAsync(x => x.UserId == user.Id && x.CodeHash == hash && x.UsedAt == null, cancellationToken);
            if (stored is null) return null;
            stored.UsedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            await audit.WriteAsync(new AuditRecord(AuditActions.MfaRecoveryCodeUsed, AuditOutcome.Success, ActorUserId: user.Id, ActorLabel: user.Email), cancellationToken);
            await email.SendAsync(new EmailMessage(user.Email, "Se usó un código de recuperación",
                "Se inició sesión en Studio Portal con uno de tus códigos de recuperación. Si no fuiste tú, contacta a tu administrador."), cancellationToken);
            return "rec";
        }
        return null;
    }

    /// <summary>Completa el segundo factor de una sesión restringida (p. ej., tras un inicio federado sin MFA).</summary>
    public async Task CompleteSessionMfaAsync(SessionContext context, string? code, string? recoveryCode, CancellationToken cancellationToken)
    {
        var method = await VerifySecondFactorAsync(context.User, code, recoveryCode, cancellationToken);
        if (method is null)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.MfaFailed, AuditOutcome.Failure, context.Session.ActiveTenantId, context.User.Id, context.User.Email), cancellationToken);
            throw new AppException(400, "INVALID_CODE", "El código no es válido.");
        }
        context.Session.AuthMethods = string.Join(' ', context.Session.AuthMethods.Split(' ').Append(method).Distinct());
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ReauthenticateAsync(SessionContext context, string password, string? code, CancellationToken cancellationToken)
    {
        var user = context.User;
        // Cuentas solo federadas (sin contraseña local) se reautentican con el TOTP del portal.
        var ok = user.PasswordHash is null ? user.MfaEnabled : hashing.Verify(user, password ?? "") != PasswordVerificationResult.Failed;
        if (ok && user.MfaEnabled) ok = await VerifySecondFactorAsync(user, code, null, cancellationToken) is not null;
        if (!ok)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.Reauthenticated, AuditOutcome.Failure, context.Session.ActiveTenantId, user.Id, user.Email), cancellationToken);
            var policy = await policies.StrictestForUserAsync(user.Id, cancellationToken);
            await throttle.RegisterFailureAsync(ThrottleKeys.For(user.Email, request.IpAddress, null), policy, cancellationToken);
            throw new AppException(401, "REAUTHENTICATION_FAILED", "No fue posible confirmar tu identidad.");
        }
        context.Session.ReauthenticatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.Reauthenticated, AuditOutcome.Success, context.Session.ActiveTenantId, user.Id, user.Email), cancellationToken);
    }

    public async Task EnsureRecentAuthenticationAsync(SessionContext context, CancellationToken cancellationToken)
    {
        var policy = await policies.EffectiveAsync(context.Session.ActiveTenantId, cancellationToken);
        var last = context.Session.ReauthenticatedAt ?? context.Session.AuthenticatedAt;
        if (time.GetUtcNow() - last > TimeSpan.FromMinutes(policy.ReauthenticationMinutes))
            throw new AppException(428, "REAUTHENTICATION_REQUIRED", "Confirma tu identidad para realizar este cambio.");
    }

    /// <summary>Cambia de organización: valida membresía en el servidor, rota la sesión y descarta el contexto anterior.</summary>
    public async Task<string> SwitchTenantAsync(SessionContext context, string tenantKey, CancellationToken cancellationToken)
    {
        var key = Tenant.NormalizeKey(tenantKey ?? "");
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
        var membership = tenant is null ? null : await db.Memberships.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant.Id && x.UserId == context.User.Id, cancellationToken);
        if (tenant is null || membership is null || membership.Status != MembershipStatus.Active || tenant.Status != TenantStatus.Active)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.TenantSwitched, AuditOutcome.Denied, tenant?.Id, context.User.Id, context.User.Email,
                ResourceType: "tenant", ResourceId: key), cancellationToken);
            throw AppException.Forbidden("No tienes acceso a esa organización.");
        }
        await EnsureAuthMethodAllowedAsync(tenant, context.User, context.Session.AuthMethods, cancellationToken);

        var policy = await policies.EffectiveAsync(tenant.Id, cancellationToken);
        var session = context.Session;
        var previous = session.ActiveTenantId;
        session.ActiveTenantId = tenant.Id;
        session.IdleTimeoutMinutes = policy.IdleTimeoutMinutes;
        var maxAbsolute = session.CreatedAt.AddHours(policy.AbsoluteTimeoutHours);
        if (maxAbsolute < session.AbsoluteExpiresAt) session.AbsoluteExpiresAt = maxAbsolute;
        var token = await sessions.RotateAsync(session, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.TenantSwitched, AuditOutcome.Success, tenant.Id, context.User.Id, context.User.Email,
            ResourceType: "tenant", ResourceId: tenant.Key, Details: new Dictionary<string, object?> { ["previousTenantId"] = previous }), cancellationToken);
        return token;
    }

    public async Task LogoutAsync(SessionContext context, bool global, CancellationToken cancellationToken)
    {
        if (global) await sessions.RevokeAllAsync(context.User.Id, "Cierre global", cancellationToken);
        else await sessions.RevokeAsync(context.Session.Id, "Cierre de sesión", cancellationToken);
        await audit.WriteAsync(new AuditRecord(global ? AuditActions.LogoutGlobal : AuditActions.Logout, AuditOutcome.Success,
            context.Session.ActiveTenantId, context.User.Id, context.User.Email, ResourceType: "session", ResourceId: context.Session.Id.ToString()), cancellationToken);
    }

    /// <summary>Respuesta siempre genérica; límite de solicitudes por correo; enlace de un uso.</summary>
    public async Task RequestRecoveryAsync(string emailInput, CancellationToken cancellationToken)
    {
        var normalized = PortalUser.NormalizeEmail(emailInput ?? "");
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Email == normalized && x.Status == UserStatus.Active, cancellationToken);
        var now = time.GetUtcNow();
        await audit.WriteAsync(new AuditRecord(AuditActions.RecoveryRequested, AuditOutcome.Success, ActorUserId: user?.Id, ActorLabel: normalized, ActorType: ActorType.Anonymous), cancellationToken);
        if (user is null || user.PasswordHash is null) return;
        var policy = await policies.StrictestForUserAsync(user.Id, cancellationToken);
        var recent = await db.OneTimeTokens.CountAsync(x => x.UserId == user.Id && x.Purpose == OneTimeTokenPurpose.PasswordReset && x.CreatedAt > now.AddHours(-1), cancellationToken);
        if (recent >= policy.RecoveryRequestsPerHour) return;

        // Un enlace nuevo invalida los anteriores.
        await db.OneTimeTokens.Where(x => x.UserId == user.Id && x.Purpose == OneTimeTokenPurpose.PasswordReset && x.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, now), cancellationToken);
        var token = Tokens.New();
        db.OneTimeTokens.Add(new OneTimeToken
        {
            Purpose = OneTimeTokenPurpose.PasswordReset, TokenHash = Tokens.Hash(token), UserId = user.Id,
            CreatedAt = now, ExpiresAt = now.AddMinutes(policy.RecoveryTokenMinutes)
        });
        await db.SaveChangesAsync(cancellationToken);
        var link = $"{portal.Value.PublicOrigin.TrimEnd('/')}/recuperar#token={token}";
        await email.SendAsync(new EmailMessage(user.Email, "Recupera tu acceso a Studio Portal",
            $"Recibimos una solicitud para restablecer tu contraseña. El enlace vence en {policy.RecoveryTokenMinutes} minutos y sirve una sola vez:\n\n{link}\n\nSi no la solicitaste, ignora este mensaje."), cancellationToken);
    }

    public Task CompleteRecoveryAsync(string token, string newPassword, CancellationToken cancellationToken) =>
        InTokenTransactionAsync(async () => { await CompleteRecoveryCoreAsync(token, newPassword, cancellationToken); return true; }, cancellationToken);

    private async Task CompleteRecoveryCoreAsync(string token, string newPassword, CancellationToken cancellationToken)
    {
        var record = await ConsumeAsync(token, OneTimeTokenPurpose.PasswordReset, cancellationToken)
            ?? throw new AppException(400, "INVALID_TOKEN", "El enlace no es válido o ya venció. Solicita uno nuevo.");
        var user = await db.Users.SingleAsync(x => x.Id == record.UserId, cancellationToken);
        await SetPasswordAsync(user, newPassword, cancellationToken);
        await sessions.RevokeAllAsync(user.Id, "Contraseña restablecida", cancellationToken);
        await throttle.ResetAccountAsync(ThrottleKeys.For(user.Email, null, null).Account, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.RecoveryCompleted, AuditOutcome.Success, ActorUserId: user.Id, ActorLabel: user.Email), cancellationToken);
        await email.SendAsync(new EmailMessage(user.Email, "Tu contraseña cambió",
            "La contraseña de tu cuenta de Studio Portal se restableció y se cerraron todas tus sesiones. Si no fuiste tú, contacta a tu administrador."), cancellationToken);
    }

    public async Task ChangePasswordAsync(SessionContext context, string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        if (hashing.Verify(context.User, currentPassword ?? "") == PasswordVerificationResult.Failed)
            throw new AppException(400, "INVALID_PASSWORD", "La contraseña actual no es correcta.");
        await SetPasswordAsync(context.User, newPassword, cancellationToken);
        // La sesión actual sigue con el nuevo sello; las demás se cierran.
        context.Session.UserSecurityStamp = context.User.SecurityStamp;
        await db.SaveChangesAsync(cancellationToken);
        await sessions.RevokeAllAsync(context.User.Id, "Contraseña cambiada", cancellationToken, except: context.Session.Id);
        await audit.WriteAsync(new AuditRecord(AuditActions.PasswordChanged, AuditOutcome.Success, context.Session.ActiveTenantId, context.User.Id, context.User.Email), cancellationToken);
        await email.SendAsync(new EmailMessage(context.User.Email, "Tu contraseña cambió", "La contraseña de tu cuenta de Studio Portal cambió. Si no fuiste tú, contacta a tu administrador."), cancellationToken);
    }

    public Task<PortalUser> AcceptInvitationAsync(string token, string? displayName, string password, CancellationToken cancellationToken) =>
        InTokenTransactionAsync(() => AcceptInvitationCoreAsync(token, displayName, password, cancellationToken), cancellationToken);

    private async Task<PortalUser> AcceptInvitationCoreAsync(string token, string? displayName, string password, CancellationToken cancellationToken)
    {
        var record = await ConsumeAsync(token, OneTimeTokenPurpose.Invitation, cancellationToken)
            ?? throw new AppException(400, "INVALID_TOKEN", "La invitación no es válida o ya venció.");
        var user = await db.Users.SingleAsync(x => x.Id == record.UserId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(displayName)) user.DisplayName = displayName.Trim();
        if (user.PasswordHash is null) await SetPasswordAsync(user, password, cancellationToken);
        else if (hashing.Verify(user, password ?? "") == PasswordVerificationResult.Failed)
            throw new AppException(400, "INVALID_PASSWORD", "Ya tienes una cuenta: ingresa tu contraseña actual para aceptar la invitación.");
        user.EmailVerified = true;
        var membership = await db.Memberships.SingleAsync(x => x.TenantId == record.TenantId && x.UserId == user.Id, cancellationToken);
        if (membership.Status == MembershipStatus.Invited) membership.Status = MembershipStatus.Active;
        membership.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.MembershipChanged, AuditOutcome.Success, record.TenantId, user.Id, user.Email,
            ResourceType: "membership", ResourceId: membership.Id.ToString(), Details: new Dictionary<string, object?> { ["status"] = "accepted" }), cancellationToken);
        return user;
    }

    /// <summary>Crea el primer administrador de plataforma con un token de instalación de un solo uso.</summary>
    public Task<PortalUser> CompleteBootstrapAsync(string token, string emailInput, string displayName, string password, CancellationToken cancellationToken) =>
        InTokenTransactionAsync(() => CompleteBootstrapCoreAsync(token, emailInput, displayName, password, cancellationToken), cancellationToken);

    private async Task<PortalUser> CompleteBootstrapCoreAsync(string token, string emailInput, string displayName, string password, CancellationToken cancellationToken)
    {
        if (await db.PlatformRoles.AnyAsync(x => x.Role == PlatformRole.PlatformAdmin, cancellationToken))
            throw new AppException(409, "ALREADY_BOOTSTRAPPED", "La plataforma ya tiene un administrador.");
        var record = await ConsumeAsync(token, OneTimeTokenPurpose.Bootstrap, cancellationToken)
            ?? throw new AppException(400, "INVALID_TOKEN", "El token de instalación no es válido o ya venció.");
        var normalized = PortalUser.NormalizeEmail(emailInput ?? "");
        if (!IsEmail(normalized)) throw AppException.Validation("Ingresa un correo válido.");
        if (string.IsNullOrWhiteSpace(displayName)) throw AppException.Validation("Ingresa tu nombre.");
        var now = time.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == normalized, cancellationToken)
                   ?? new PortalUser { Email = normalized, DisplayName = displayName.Trim(), CreatedAt = now };
        if (db.Users.Entry(user).State == EntityState.Detached) db.Users.Add(user);
        await SetPasswordAsync(user, password, cancellationToken);
        user.EmailVerified = true;
        db.PlatformRoles.Add(new PlatformRoleAssignment { UserId = user.Id, Role = PlatformRole.PlatformAdmin, CreatedAt = now, CreatedBy = "bootstrap" });
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.BootstrapCompleted, AuditOutcome.Success, null, user.Id, user.Email, ActorType.System,
            ResourceType: "platform-admin", ResourceId: user.Id.ToString()), cancellationToken);
        _ = record;
        return user;
    }

    /// <summary>Genera el token de instalación (lo invoca el comando de consola, nunca una API pública).</summary>
    public async Task<string> CreateBootstrapTokenAsync(CancellationToken cancellationToken)
    {
        if (await db.PlatformRoles.AnyAsync(x => x.Role == PlatformRole.PlatformAdmin, cancellationToken))
            throw new AppException(409, "ALREADY_BOOTSTRAPPED", "La plataforma ya tiene un administrador.");
        var now = time.GetUtcNow();
        await db.OneTimeTokens.Where(x => x.Purpose == OneTimeTokenPurpose.Bootstrap && x.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, now), cancellationToken);
        var token = Tokens.New();
        db.OneTimeTokens.Add(new OneTimeToken { Purpose = OneTimeTokenPurpose.Bootstrap, TokenHash = Tokens.Hash(token), CreatedAt = now, ExpiresAt = now.AddHours(options.Value.BootstrapHours) });
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    // ---------- MFA ----------

    public sealed record MfaEnrollment(string Secret, string ProvisioningUri);

    public async Task<MfaEnrollment> BeginMfaEnrollmentAsync(SessionContext context, CancellationToken cancellationToken)
    {
        var user = context.User;
        if (user.MfaEnabled) throw AppException.Conflict("MFA_ALREADY_ENABLED", "El segundo factor ya está activo.");
        var secret = Totp.NewSecret();
        var encoded = Base32.Encode(secret);
        user.MfaSecretProtected = secrets.Protect(MfaPurpose, encoded);
        user.MfaLastUsedStep = null;
        await db.SaveChangesAsync(cancellationToken);
        return new MfaEnrollment(encoded, Totp.ProvisioningUri(options.Value.TotpIssuer, user.Email, secret));
    }

    public async Task<IReadOnlyList<string>> ConfirmMfaEnrollmentAsync(SessionContext context, string code, CancellationToken cancellationToken)
    {
        var user = context.User;
        if (user.MfaEnabled || user.MfaSecretProtected is null) throw AppException.Conflict("MFA_NOT_PENDING", "No hay una inscripción pendiente.");
        var secret = Base32.Decode(secrets.Unprotect(MfaPurpose, user.MfaSecretProtected));
        var step = Totp.Verify(secret, code ?? "", time.GetUtcNow(), null) ?? throw new AppException(400, "INVALID_CODE", "El código no es válido. Revisa la hora de tu dispositivo.");
        user.MfaEnabled = true;
        user.MfaLastUsedStep = step;
        var codes = await RegenerateRecoveryCodesAsync(user, cancellationToken);
        // Completa el segundo factor de la sesión actual y rota su identificador.
        context.Session.AuthMethods = string.Join(' ', context.Session.AuthMethods.Split(' ').Append("otp").Distinct());
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.MfaEnrolled, AuditOutcome.Success, context.Session.ActiveTenantId, user.Id, user.Email), cancellationToken);
        await email.SendAsync(new EmailMessage(user.Email, "Segundo factor activado", "Activaste la verificación en dos pasos en Studio Portal."), cancellationToken);
        return codes;
    }

    public async Task DisableMfaAsync(SessionContext context, CancellationToken cancellationToken)
    {
        await EnsureRecentAuthenticationAsync(context, cancellationToken);
        var policy = await policies.StrictestForUserAsync(context.User.Id, cancellationToken);
        if (policy.MfaRequiredForAll || await access.IsAdministratorAnywhereAsync(context.User.Id, cancellationToken))
            throw new AppException(409, "MFA_REQUIRED", "Tu política exige el segundo factor; no se puede desactivar.");
        context.User.MfaEnabled = false;
        context.User.MfaSecretProtected = null;
        await db.MfaRecoveryCodes.Where(x => x.UserId == context.User.Id).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.MfaDisabled, AuditOutcome.Success, context.Session.ActiveTenantId, context.User.Id, context.User.Email), cancellationToken);
    }

    public async Task<IReadOnlyList<string>> RegenerateRecoveryCodesAsync(PortalUser user, CancellationToken cancellationToken)
    {
        await db.MfaRecoveryCodes.Where(x => x.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
        var now = time.GetUtcNow();
        var codes = Enumerable.Range(0, 10).Select(_ => Tokens.NewRecoveryCode()).ToList();
        foreach (var code in codes)
            db.MfaRecoveryCodes.Add(new MfaRecoveryCode { UserId = user.Id, CodeHash = Tokens.Hash(Tokens.NormalizeRecoveryCode(code)), CreatedAt = now });
        await db.SaveChangesAsync(cancellationToken);
        return codes;
    }

    // ---------- Apoyo ----------

    public async Task SetPasswordAsync(PortalUser user, string password, CancellationToken cancellationToken)
    {
        var policy = await policies.StrictestForUserAsync(user.Id, cancellationToken);
        var errors = await passwordPolicy.ValidateAsync(password ?? "", policy, user.Email, cancellationToken);
        if (errors.Count > 0) throw AppException.Validation("La contraseña no cumple la política.", [.. errors]);
        user.PasswordHash = hashing.Hash(user, password!);
        user.PasswordChangedAt = time.GetUtcNow();
        user.MustChangePassword = false;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Reglas del tenant sobre el método de autenticación de la sesión (local deshabilitado, proveedor exigido).</summary>
    public async Task EnsureAuthMethodAllowedAsync(Tenant tenant, PortalUser user, string methods, CancellationToken cancellationToken)
    {
        var policy = await policies.EffectiveAsync(tenant.Id, cancellationToken);
        var local = methods.Split(' ').Contains("pwd");
        if (local && !policy.AllowLocalAccounts)
            throw new AppException(403, "LOCAL_LOGIN_DISABLED", "Esta organización exige iniciar sesión con su proveedor corporativo.");
        if (local)
        {
            var domain = user.Email.Split('@').LastOrDefault() ?? "";
            var enforced = await db.IdentityProviders.AsNoTracking().AnyAsync(x => x.TenantId == tenant.Id && x.Enforced && x.Status == IdentityProviderStatus.Active, cancellationToken)
                           && await db.TenantDomains.AsNoTracking().AnyAsync(x => x.TenantId == tenant.Id && x.Verified && x.Domain == domain, cancellationToken);
            if (enforced) throw new AppException(403, "FEDERATED_LOGIN_REQUIRED", "Esta organización exige iniciar sesión con su proveedor corporativo.");
        }
        if (methods.Split(' ').Contains("social") && !policy.AllowSocialLogin)
            throw new AppException(403, "SOCIAL_LOGIN_DISABLED", "Esta organización no permite cuentas sociales.");
    }

    private async Task<Guid?> ChooseInitialTenantAsync(PortalUser user, string? tenantKey, string methods, CancellationToken cancellationToken)
    {
        var memberships = await db.Memberships.AsNoTracking().Include(x => x.Tenant)
            .Where(x => x.UserId == user.Id && x.Status == MembershipStatus.Active && x.Tenant!.Status == TenantStatus.Active)
            .ToListAsync(cancellationToken);
        Membership? chosen = null;
        if (!string.IsNullOrWhiteSpace(tenantKey)) chosen = memberships.SingleOrDefault(x => x.Tenant!.Key == Tenant.NormalizeKey(tenantKey));
        else if (memberships.Count == 1) chosen = memberships[0];
        if (chosen is null) return null;
        try
        {
            await EnsureAuthMethodAllowedAsync(chosen.Tenant!, user, methods, cancellationToken);
            return chosen.TenantId;
        }
        catch (AppException)
        {
            return null;
        }
    }

    /// <summary>
    /// Consumir un token y aplicar el cambio deben ser atómicos: si la validación posterior falla (p. ej. la contraseña no cumple
    /// la política), el token no debe quedar quemado y el usuario puede corregir y reintentar.
    /// </summary>
    private async Task<T> InTokenTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var database = ((DbContext)db).Database;
        if (database.CurrentTransaction is not null) return await action();
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await action();
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            ((DbContext)db).ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<OneTimeToken?> ConsumeAsync(string token, OneTimeTokenPurpose purpose, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var hash = Tokens.Hash(token);
        var now = time.GetUtcNow();
        // Consumo atómico: solo una petición concurrente puede usar el token.
        var updated = await db.OneTimeTokens.Where(x => x.TokenHash == hash && x.Purpose == purpose && x.ConsumedAt == null && x.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, now), cancellationToken);
        if (updated != 1) return null;
        return await db.OneTimeTokens.AsNoTracking().SingleAsync(x => x.TokenHash == hash, cancellationToken);
    }

    private async Task<LoginResult> FailAsync(ThrottleKeys keys, SecurityPolicySettings policy, Guid? userId, string email, string reason, CancellationToken cancellationToken)
    {
        if (options.Value.ProgressiveDelay)
        {
            var delay = await throttle.DelayAsync(keys, cancellationToken);
            if (delay > TimeSpan.Zero) await Task.Delay(delay, time, cancellationToken);
        }
        var locked = await throttle.RegisterFailureAsync(keys, policy, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.LoginFailed, AuditOutcome.Failure, ActorUserId: userId, ActorLabel: email, ActorType: ActorType.Anonymous,
            Details: new Dictionary<string, object?> { ["reason"] = reason }), cancellationToken);
        if (locked)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.LoginLocked, AuditOutcome.Denied, ActorUserId: userId, ActorLabel: email, ActorType: ActorType.Anonymous,
                Details: new Dictionary<string, object?> { ["lockoutMinutes"] = policy.LockoutMinutes }), cancellationToken);
            return new LoginResult(LoginOutcome.Locked);
        }
        return new LoginResult(LoginOutcome.Failed);
    }

    public static bool IsEmail(string value) =>
        value.Length is > 3 and <= 254 && value.Count(c => c == '@') == 1 && value.IndexOf('@') > 0 && value.IndexOf('@') < value.Length - 3
        && value.Split('@')[1].Contains('.') && !value.Any(char.IsWhiteSpace);

    public static string GenericLoginFailureMessage => GenericFailure;

    private sealed record ChallengePayload(string? TenantKey, bool MfaRequired);
}
