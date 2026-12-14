using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Security;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

/// <summary>Afirmaciones ya validadas (firma, emisor, audiencia, vigencia y nonce) de un proveedor externo.</summary>
public sealed record ExternalClaims(string Issuer, string Subject, string? Email, bool EmailVerified, string? Name, IReadOnlyList<string> Groups, IReadOnlyList<string> Amr, string? Acr);

public sealed record ExternalAuthorizeRequest(Uri AuthorizationUrl);

/// <summary>Cliente OIDC (Authorization Code + PKCE S256, state y nonce) hacia proveedores externos.</summary>
public interface IExternalOidcClient
{
    Task<Uri> BuildAuthorizeUrlAsync(IdentityProviderConfig provider, string clientSecret, string redirectUri, string state, string nonce, string codeChallenge, CancellationToken cancellationToken);
    Task<ExternalClaims> RedeemAsync(IdentityProviderConfig provider, string? clientSecret, string redirectUri, string code, string codeVerifier, string nonce, CancellationToken cancellationToken);
    Task<string> TestAsync(IdentityProviderConfig provider, CancellationToken cancellationToken);
}

public sealed record ProviderDto(Guid Id, string Key, string DisplayName, string Kind, string Status, string Authority, string ClientId, bool HasSecret, string Scopes,
    string Provisioning, string GroupMappingsJson, bool Enforced, string? RequiredAcr, DateTimeOffset? LastTestAt, string? LastTestResult, bool CanRevert);

public sealed record ProviderInput(string Key, string DisplayName, IdentityProviderKind Kind, string Authority, string ClientId, string? ClientSecret, string? Scopes,
    ProvisioningMode Provisioning, string? GroupMappingsJson, bool Enforced, string? RequiredAcr);

public sealed record LoginProviderDto(string TenantKey, string Key, string DisplayName, string Kind);

public enum ExternalMode { Login = 1, Link = 2, Invitation = 3 }

/// <summary>
/// Federación: configuración por tenant, prueba, activación con reversión y vinculación por emisor+sujeto.
/// Nunca fusiona identidades por coincidencia de correo.
/// </summary>
public sealed class FederationService(IPortalDb db, AccessService access, IAuditLog audit, ISecretProtector secrets, IExternalOidcClient oidc,
    AuthService auth, Microsoft.Extensions.Options.IOptions<PortalOptions> portal, TimeProvider time)
{
    public const string SecretPurpose = "Studio.Portal.IdpSecret.v1";
    public string CallbackUri => portal.Value.PublicOrigin.TrimEnd('/') + "/api/v1/auth/external/callback";

    public async Task<IReadOnlyList<ProviderDto>> ListAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.IdentityProvidersManage, audit, cancellationToken);
        var items = await db.IdentityProviders.AsNoTracking().Where(x => x.TenantId == tenantId).OrderBy(x => x.DisplayName).ToListAsync(cancellationToken);
        return items.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<LoginProviderDto>> LoginOptionsAsync(string? tenantKey, string? emailDomain, CancellationToken cancellationToken)
    {
        var query = from p in db.IdentityProviders.AsNoTracking() join t in db.Tenants.AsNoTracking() on p.TenantId equals t.Id
                    where p.Status == IdentityProviderStatus.Active && t.Status == TenantStatus.Active
                    select new { p, t.Key };
        if (!string.IsNullOrWhiteSpace(tenantKey)) query = query.Where(x => x.Key == tenantKey);
        else if (!string.IsNullOrWhiteSpace(emailDomain))
        {
            // El dominio del correo solo orienta: sugiere el proveedor del tenant que verificó el dominio.
            var domain = emailDomain.Trim().ToLowerInvariant();
            query = query.Where(x => db.TenantDomains.Any(d => d.TenantId == x.p.TenantId && d.Domain == domain && d.Verified));
        }
        else return [];
        return (await query.ToListAsync(cancellationToken)).Select(x => new LoginProviderDto(x.Key, x.p.Key, x.p.DisplayName, x.p.Kind.ToString())).ToList();
    }

    public async Task<ProviderDto> SaveAsync(Actor actor, Guid? id, ProviderInput input, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.IdentityProvidersManage, audit, cancellationToken);
        if (input.Kind is IdentityProviderKind.Saml2 or IdentityProviderKind.Negotiate)
            throw AppException.Validation("SAML 2.0 y Negotiate/Kerberos se integran mediante adaptadores separados (ver docs/sso.md).");
        if (!Uri.TryCreate(input.Authority, UriKind.Absolute, out var authority) || authority.Scheme != Uri.UriSchemeHttps)
            throw AppException.Validation("La autoridad debe ser una URL HTTPS.");
        if (string.IsNullOrWhiteSpace(input.ClientId)) throw AppException.Validation("El identificador de cliente es obligatorio.");
        try { JsonSerializer.Deserialize<Dictionary<string, string>>(input.GroupMappingsJson ?? "{}"); }
        catch (JsonException) { throw AppException.Validation("El mapeo de grupos debe ser un objeto JSON { \"idExterno\": \"claveGrupo\" }."); }

        IdentityProviderConfig provider;
        if (id is null)
        {
            var key = Tenant.NormalizeKey(input.Key ?? "");
            if (!Tenant.IsValidKey(key)) throw AppException.Validation("Clave no válida.");
            if (await db.IdentityProviders.AnyAsync(x => x.TenantId == tenantId && x.Key == key, cancellationToken)) throw AppException.Conflict("IDP_KEY_TAKEN", "Ya existe un proveedor con esa clave.");
            provider = new IdentityProviderConfig { TenantId = tenantId, Key = key, DisplayName = input.DisplayName.Trim(), Authority = authority.ToString().TrimEnd('/'), ClientId = input.ClientId.Trim(), CreatedAt = time.GetUtcNow() };
            db.IdentityProviders.Add(provider);
        }
        else
        {
            provider = await db.IdentityProviders.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
            provider.PreviousConfigJson = JsonSerializer.Serialize(Snapshot(provider));
        }
        provider.DisplayName = input.DisplayName.Trim();
        provider.Kind = input.Kind;
        provider.Authority = authority.ToString().TrimEnd('/');
        provider.ClientId = input.ClientId.Trim();
        if (!string.IsNullOrEmpty(input.ClientSecret)) provider.ClientSecretProtected = secrets.Protect(SecretPurpose, input.ClientSecret);
        provider.Scopes = string.IsNullOrWhiteSpace(input.Scopes) ? "openid profile email" : input.Scopes.Trim();
        provider.Provisioning = input.Provisioning;
        provider.GroupMappingsJson = string.IsNullOrWhiteSpace(input.GroupMappingsJson) ? "{}" : input.GroupMappingsJson;
        provider.RequiredAcr = string.IsNullOrWhiteSpace(input.RequiredAcr) ? null : input.RequiredAcr.Trim();
        // Un cambio de configuración vuelve a borrador: hay que probarlo antes de activarlo.
        provider.Status = provider.Status == IdentityProviderStatus.Disabled ? IdentityProviderStatus.Disabled : IdentityProviderStatus.Draft;
        provider.Enforced = false;
        provider.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.ProviderChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "identity-provider", ResourceId: provider.Key,
            Details: new Dictionary<string, object?> { ["change"] = "saved", ["authority"] = provider.Authority }), cancellationToken);
        if (input.Enforced) return await ActivateAsync(actor, provider.Id, enforce: true, cancellationToken);
        return ToDto(provider);
    }

    /// <summary>Prueba de conexión: descubrimiento y llaves del emisor. El diagnóstico no incluye secretos.</summary>
    public async Task<ProviderDto> TestAsync(Actor actor, Guid id, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.IdentityProvidersManage, audit, cancellationToken);
        var provider = await db.IdentityProviders.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        string result;
        try { result = await oidc.TestAsync(provider, cancellationToken); }
        catch (Exception ex) when (ex is not OperationCanceledException) { result = "Error: " + ex.GetType().Name; }
        provider.LastTestAt = time.GetUtcNow();
        provider.LastTestResult = result;
        if (result == "ok" && provider.Status == IdentityProviderStatus.Draft) provider.Status = IdentityProviderStatus.Tested;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.ProviderChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "identity-provider", ResourceId: provider.Key,
            Details: new Dictionary<string, object?> { ["change"] = "tested", ["result"] = result }), cancellationToken);
        return ToDto(provider);
    }

    /// <summary>
    /// Activa el proveedor. Para exigirlo (deshabilitar el acceso local de los dominios del tenant) debe haber
    /// pasado la prueba y existir una vía administrativa de recuperación: un administrador de plataforma con MFA.
    /// </summary>
    public async Task<ProviderDto> ActivateAsync(Actor actor, Guid id, bool enforce, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.IdentityProvidersManage, audit, cancellationToken);
        var provider = await db.IdentityProviders.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        if (provider.LastTestResult != "ok") throw AppException.Conflict("IDP_NOT_TESTED", "Prueba la conexión del proveedor antes de activarlo.");
        if (enforce)
        {
            var recovery = await db.PlatformRoles.AnyAsync(x => x.Role == PlatformRole.PlatformAdmin && db.Users.Any(u => u.Id == x.UserId && u.Status == UserStatus.Active && u.MfaEnabled), cancellationToken);
            if (!recovery) throw AppException.Conflict("NO_RECOVERY_PATH", "No hay una vía administrativa de recuperación (administrador de plataforma activo con MFA).");
        }
        provider.Status = IdentityProviderStatus.Active;
        provider.Enforced = enforce;
        provider.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.ProviderChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "identity-provider", ResourceId: provider.Key,
            Details: new Dictionary<string, object?> { ["change"] = "activated", ["enforced"] = enforce }), cancellationToken);
        return ToDto(provider);
    }

    public async Task<ProviderDto> DisableAsync(Actor actor, Guid id, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.IdentityProvidersManage, audit, cancellationToken);
        var provider = await db.IdentityProviders.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        provider.Status = IdentityProviderStatus.Disabled;
        provider.Enforced = false;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.ProviderChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "identity-provider", ResourceId: provider.Key,
            Details: new Dictionary<string, object?> { ["change"] = "disabled" }), cancellationToken);
        return ToDto(provider);
    }

    /// <summary>Restaura la configuración anterior (queda en borrador para volver a probarla).</summary>
    public async Task<ProviderDto> RevertAsync(Actor actor, Guid id, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.IdentityProvidersManage, audit, cancellationToken);
        var provider = await db.IdentityProviders.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        var previous = provider.PreviousConfigJson is null ? null : JsonSerializer.Deserialize<ProviderSnapshot>(provider.PreviousConfigJson)
            ?? throw AppException.Conflict("NOTHING_TO_REVERT", "No hay configuración anterior.");
        if (previous is null) throw AppException.Conflict("NOTHING_TO_REVERT", "No hay configuración anterior.");
        provider.PreviousConfigJson = JsonSerializer.Serialize(Snapshot(provider));
        provider.DisplayName = previous.DisplayName; provider.Kind = previous.Kind; provider.Authority = previous.Authority; provider.ClientId = previous.ClientId;
        provider.ClientSecretProtected = previous.ClientSecretProtected; provider.Scopes = previous.Scopes; provider.Provisioning = previous.Provisioning;
        provider.GroupMappingsJson = previous.GroupMappingsJson; provider.RequiredAcr = previous.RequiredAcr;
        provider.Status = IdentityProviderStatus.Draft; provider.Enforced = false; provider.LastTestResult = null;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.ProviderChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "identity-provider", ResourceId: provider.Key,
            Details: new Dictionary<string, object?> { ["change"] = "reverted" }), cancellationToken);
        return ToDto(provider);
    }

    // ---------- Flujo de inicio de sesión ----------

    public async Task<Uri> BeginAsync(string tenantKey, string providerKey, ExternalMode mode, Guid? linkUserId, string? invitationToken, CancellationToken cancellationToken)
    {
        var provider = await (from p in db.IdentityProviders.AsNoTracking() join t in db.Tenants.AsNoTracking() on p.TenantId equals t.Id
                              where t.Key == tenantKey && p.Key == providerKey && t.Status == TenantStatus.Active
                              select p).SingleOrDefaultAsync(cancellationToken) ?? throw AppException.NotFound("El proveedor no existe.");
        if (provider.Status != IdentityProviderStatus.Active && !(mode == ExternalMode.Link && provider.Status == IdentityProviderStatus.Tested))
            throw AppException.Forbidden("El proveedor no está activo.");
        var state = Tokens.New();
        var nonce = Tokens.New();
        var verifier = Tokens.New(48);
        var challenge = Tokens.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var now = time.GetUtcNow();
        db.OneTimeTokens.Add(new OneTimeToken
        {
            Purpose = OneTimeTokenPurpose.ExternalLogin, TokenHash = Tokens.Hash(state), TenantId = provider.TenantId, UserId = linkUserId,
            PayloadJson = JsonSerializer.Serialize(new FlowPayload(provider.Id, mode, nonce, secrets.Protect(SecretPurpose, verifier), invitationToken is null ? null : Tokens.Hash(invitationToken))),
            CreatedAt = now, ExpiresAt = now.AddMinutes(10)
        });
        await db.SaveChangesAsync(cancellationToken);
        var secret = provider.ClientSecretProtected is null ? "" : secrets.Unprotect(SecretPurpose, provider.ClientSecretProtected);
        return await oidc.BuildAuthorizeUrlAsync(provider, secret, CallbackUri, state, nonce, challenge, cancellationToken);
    }

    public async Task<LoginResult> CompleteAsync(string state, string code, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var hash = Tokens.Hash(state ?? "");
        var updated = await db.OneTimeTokens.Where(x => x.TokenHash == hash && x.Purpose == OneTimeTokenPurpose.ExternalLogin && x.ConsumedAt == null && x.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, now), cancellationToken);
        if (updated != 1) throw new AppException(400, "INVALID_STATE", "La solicitud de inicio de sesión no es válida o venció.");
        var record = await db.OneTimeTokens.AsNoTracking().SingleAsync(x => x.TokenHash == hash, cancellationToken);
        var flow = JsonSerializer.Deserialize<FlowPayload>(record.PayloadJson!)!;
        var provider = await db.IdentityProviders.AsNoTracking().SingleAsync(x => x.Id == flow.ProviderId, cancellationToken);
        var secret = provider.ClientSecretProtected is null ? null : secrets.Unprotect(SecretPurpose, provider.ClientSecretProtected);
        var claims = await oidc.RedeemAsync(provider, secret, CallbackUri, code, secrets.Unprotect(SecretPurpose, flow.ProtectedVerifier), flow.Nonce, cancellationToken);
        if (provider.RequiredAcr is { } acr && claims.Acr != acr)
            throw await RejectAsync(provider, claims, "El nivel de autenticación del proveedor no es suficiente.", cancellationToken);
        var user = await ResolveUserAsync(provider, claims, flow.Mode, record.UserId, flow.InvitationHash, cancellationToken);
        var methods = "fed" + (provider.Kind is IdentityProviderKind.Google or IdentityProviderKind.MicrosoftAccount ? " social" : "")
                      + (claims.Amr.Any(a => a is "mfa" or "otp" or "hwk" or "swk") ? " mfa" : "");
        var tenantKey = await db.Tenants.Where(x => x.Id == provider.TenantId).Select(x => x.Key).SingleAsync(cancellationToken);
        // Si el proveedor no acreditó MFA y el usuario lo requiere (o lo tiene activo), la sesión queda restringida hasta verificar el TOTP del portal.
        var mfaRequired = (user.MfaEnabled || await access.IsAdministratorAnywhereAsync(user.Id, cancellationToken)) && !methods.Contains("mfa", StringComparison.Ordinal);
        return await auth.CompleteLoginAsync(user, methods, mfaRequired, tenantKey, cancellationToken);
    }

    /// <summary>Resuelve el usuario por emisor+sujeto. Sin vínculo previo solo entra por invitación, vínculo explícito o aprovisionamiento configurado.</summary>
    public async Task<PortalUser> ResolveUserAsync(IdentityProviderConfig provider, ExternalClaims claims, ExternalMode mode, Guid? linkUserId, string? invitationHash, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var link = await db.ExternalIdentities.SingleOrDefaultAsync(x => x.Issuer == claims.Issuer && x.Subject == claims.Subject, cancellationToken);
        PortalUser? user;
        if (link is not null)
        {
            if (mode == ExternalMode.Link && link.UserId != linkUserId) throw await RejectAsync(provider, claims, "Esta identidad ya está vinculada a otra cuenta.", cancellationToken);
            user = await db.Users.SingleAsync(x => x.Id == link.UserId, cancellationToken);
            link.LastUsedAt = now;
        }
        else if (mode == ExternalMode.Link && linkUserId is { } uid)
        {
            user = await db.Users.SingleAsync(x => x.Id == uid, cancellationToken);
            db.ExternalIdentities.Add(new ExternalIdentity { UserId = uid, ProviderId = provider.Id, Issuer = claims.Issuer, Subject = claims.Subject, EmailAtLink = claims.Email, LinkedAt = now });
        }
        else if (mode == ExternalMode.Invitation && invitationHash is not null)
        {
            var invitation = await db.OneTimeTokens.SingleOrDefaultAsync(x => x.TokenHash == invitationHash && x.Purpose == OneTimeTokenPurpose.Invitation && x.ConsumedAt == null
                                                                             && x.ExpiresAt > now && x.TenantId == provider.TenantId, cancellationToken)
                ?? throw await RejectAsync(provider, claims, "La invitación no es válida.", cancellationToken);
            invitation.ConsumedAt = now;
            user = await db.Users.SingleAsync(x => x.Id == invitation.UserId, cancellationToken);
            db.ExternalIdentities.Add(new ExternalIdentity { UserId = user.Id, ProviderId = provider.Id, Issuer = claims.Issuer, Subject = claims.Subject, EmailAtLink = claims.Email, LinkedAt = now });
            var membership = await db.Memberships.SingleAsync(x => x.TenantId == provider.TenantId && x.UserId == user.Id, cancellationToken);
            if (membership.Status == MembershipStatus.Invited) membership.Status = MembershipStatus.Active;
        }
        else if (provider.Provisioning == ProvisioningMode.VerifiedDomain && claims.Email is { } email && claims.EmailVerified)
        {
            var normalized = PortalUser.NormalizeEmail(email);
            var domain = normalized.Split('@').Last();
            if (!await db.TenantDomains.AnyAsync(x => x.TenantId == provider.TenantId && x.Domain == domain && x.Verified, cancellationToken))
                throw await RejectAsync(provider, claims, "El dominio del correo no está verificado por la organización.", cancellationToken);
            // Una cuenta existente con el mismo correo NO se hereda: el titular debe vincularla desde su perfil.
            if (await db.Users.AnyAsync(x => x.Email == normalized, cancellationToken))
                throw await RejectAsync(provider, claims, "Ya existe una cuenta con este correo. Inicia sesión con ella y vincula el proveedor desde tu perfil.", cancellationToken);
            user = new PortalUser { Email = normalized, DisplayName = claims.Name ?? normalized, EmailVerified = true, CreatedAt = now };
            db.Users.Add(user);
            db.Memberships.Add(new Membership { TenantId = provider.TenantId, UserId = user.Id, Status = MembershipStatus.Active, CreatedAt = now });
            db.ExternalIdentities.Add(new ExternalIdentity { UserId = user.Id, ProviderId = provider.Id, Issuer = claims.Issuer, Subject = claims.Subject, EmailAtLink = claims.Email, LinkedAt = now });
        }
        else throw await RejectAsync(provider, claims, "No hay una cuenta vinculada a esta identidad. Solicita una invitación.", cancellationToken);

        if (user.Status != UserStatus.Active) throw await RejectAsync(provider, claims, "La cuenta está deshabilitada.", cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await SyncGroupsAsync(provider, user.Id, claims.Groups, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.ExternalLinked, AuditOutcome.Success, provider.TenantId, user.Id, user.Email, ResourceType: "identity-provider", ResourceId: provider.Key,
            Details: new Dictionary<string, object?> { ["issuer"] = claims.Issuer, ["mode"] = mode.ToString() }), cancellationToken);
        return user;
    }

    /// <summary>Solo se mapean grupos por identificadores externos aprobados en la configuración.</summary>
    private async Task SyncGroupsAsync(IdentityProviderConfig provider, Guid userId, IReadOnlyList<string> externalGroups, CancellationToken cancellationToken)
    {
        var mappings = JsonSerializer.Deserialize<Dictionary<string, string>>(provider.GroupMappingsJson) ?? [];
        if (mappings.Count == 0) return;
        var membership = await db.Memberships.SingleOrDefaultAsync(x => x.TenantId == provider.TenantId && x.UserId == userId, cancellationToken);
        if (membership is null) return;
        var wantedKeys = externalGroups.Where(mappings.ContainsKey).Select(g => mappings[g]).ToHashSet();
        var mappedGroups = await db.Groups.Where(x => x.TenantId == provider.TenantId && mappings.Values.Contains(x.Key)).ToListAsync(cancellationToken);
        var current = await db.GroupMembers.Where(x => x.MembershipId == membership.Id && mappedGroups.Select(g => g.Id).Contains(x.GroupId)).ToListAsync(cancellationToken);
        foreach (var group in mappedGroups)
        {
            var has = current.Any(x => x.GroupId == group.Id);
            if (wantedKeys.Contains(group.Key) && !has) db.GroupMembers.Add(new GroupMember { TenantId = provider.TenantId, GroupId = group.Id, MembershipId = membership.Id });
            if (!wantedKeys.Contains(group.Key) && has) db.GroupMembers.Remove(current.First(x => x.GroupId == group.Id));
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<AppException> RejectAsync(IdentityProviderConfig provider, ExternalClaims claims, string reason, CancellationToken cancellationToken)
    {
        await audit.WriteAsync(new AuditRecord(AuditActions.ExternalRejected, AuditOutcome.Denied, provider.TenantId, null, claims.Email, ActorType.Anonymous, "identity-provider", provider.Key,
            new Dictionary<string, object?> { ["issuer"] = claims.Issuer, ["reason"] = reason }), cancellationToken);
        return new AppException(403, "EXTERNAL_IDENTITY_REJECTED", reason);
    }

    private static ProviderDto ToDto(IdentityProviderConfig p) => new(p.Id, p.Key, p.DisplayName, p.Kind.ToString(), p.Status.ToString(), p.Authority, p.ClientId,
        p.ClientSecretProtected is not null, p.Scopes, p.Provisioning.ToString(), p.GroupMappingsJson, p.Enforced, p.RequiredAcr, p.LastTestAt, p.LastTestResult, p.PreviousConfigJson is not null);

    private static ProviderSnapshot Snapshot(IdentityProviderConfig p) => new(p.DisplayName, p.Kind, p.Authority, p.ClientId, p.ClientSecretProtected, p.Scopes, p.Provisioning, p.GroupMappingsJson, p.RequiredAcr);

    private sealed record ProviderSnapshot(string DisplayName, IdentityProviderKind Kind, string Authority, string ClientId, string? ClientSecretProtected, string Scopes,
        ProvisioningMode Provisioning, string GroupMappingsJson, string? RequiredAcr);

    private sealed record FlowPayload(Guid ProviderId, ExternalMode Mode, string Nonce, string ProtectedVerifier, string? InvitationHash);
}
