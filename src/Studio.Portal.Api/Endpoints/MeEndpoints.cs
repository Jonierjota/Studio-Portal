using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;

namespace Studio.Portal.Api.Endpoints;

public sealed record CodeRequest(string Code);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record LinkRequest(string TenantKey, string ProviderKey);

public static class MeEndpoints
{
    public static void MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/v1/me").WithTags("Perfil");

        // Disponible también con sesión parcial: el cliente necesita saber si falta el segundo factor.
        me.MapGet("", async (HttpContext http, IPortalDb db, AccessService access, PolicyService policies, CancellationToken ct) =>
        {
            var s = http.Session();
            var memberships = await db.Memberships.AsNoTracking().Include(x => x.Tenant)
                .Where(x => x.UserId == s.User.Id && x.Status == MembershipStatus.Active && x.Tenant!.Status == TenantStatus.Active)
                .OrderBy(x => x.Tenant!.Name)
                .Select(x => new { key = x.Tenant!.Key, name = x.Tenant.Name, logoUrl = x.Tenant.LogoUrl, primaryColor = x.Tenant.PrimaryColor })
                .ToListAsync(ct);
            IReadOnlySet<string> permissions = new HashSet<string>();
            IReadOnlySet<string> anyScope = new HashSet<string>();
            if (s.ActiveTenant is { } tenant && s.Session.IsFullyAuthenticated)
            {
                permissions = await access.TenantWidePermissionsAsync(s.User.Id, tenant.Id, ct);
                anyScope = await access.AnyScopePermissionsAsync(s.User.Id, tenant.Id, ct);
            }
            var platform = s.Session.IsFullyAuthenticated ? await access.PlatformPermissionsAsync(s.User.Id, ct) : new HashSet<string>();
            var policy = await policies.EffectiveAsync(s.ActiveTenant?.Id, ct);
            return Results.Ok(new
            {
                user = new { id = s.User.Id, email = s.User.Email, displayName = s.User.DisplayName, hasPassword = s.User.PasswordHash is not null },
                activeTenant = s.ActiveTenant is null ? null : new { key = s.ActiveTenant.Key, name = s.ActiveTenant.Name, logoUrl = s.ActiveTenant.LogoUrl, primaryColor = s.ActiveTenant.PrimaryColor },
                tenants = memberships,
                permissions = permissions.OrderBy(x => x),
                scopedPermissions = anyScope.Except(permissions).OrderBy(x => x),
                platformPermissions = platform.OrderBy(x => x),
                mfa = new { enabled = s.User.MfaEnabled, required = s.Session.MfaRequired, complete = s.Session.IsFullyAuthenticated },
                session = new { id = s.Session.Id, idleTimeoutMinutes = s.Session.IdleTimeoutMinutes, absoluteExpiresAt = s.Session.AbsoluteExpiresAt, methods = s.Session.AuthMethods },
                policy = new { policy.PasswordMinLength, policy.PasswordMaxLength }
            });
        }).RequireAuthorization(Policies.PartialSession);

        me.MapGet("/sessions", async (HttpContext http, SessionService sessions, CancellationToken ct) =>
            Results.Ok(await sessions.ListAsync(http.Session().User.Id, http.Session().Session.Id, ct))).RequireAuthorization(Policies.Session);

        me.MapDelete("/sessions/{id:guid}", async (Guid id, HttpContext http, IPortalDb db, SessionService sessions, IAuditLog audit, CancellationToken ct) =>
        {
            var s = http.Session();
            if (!await db.Sessions.AnyAsync(x => x.Id == id && x.UserId == s.User.Id, ct)) return Results.NotFound();
            await sessions.RevokeAsync(id, "Revocada por el titular", ct);
            await audit.WriteAsync(new AuditRecord(AuditActions.SessionRevoked, AuditOutcome.Success, s.Session.ActiveTenantId, s.User.Id, s.User.Email, ResourceType: "session", ResourceId: id.ToString()), ct);
            return Results.NoContent();
        }).RequireAuthorization(Policies.Session);

        me.MapPost("/mfa/enroll", async (HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var enrollment = await auth.BeginMfaEnrollmentAsync(http.Session(), ct);
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(enrollment.ProvisioningUri, QRCodeGenerator.ECCLevel.M);
            var svg = new SvgQRCode(data).GetGraphic(5);
            // El QR y el secreto se entregan una sola vez, con no-store, solo al titular autenticado.
            return Results.Ok(new { secret = enrollment.Secret, qrSvg = svg });
        }).RequireAuthorization(Policies.PartialSession);

        me.MapPost("/mfa/confirm", async (CodeRequest request, HttpContext http, AuthService auth, SessionService sessions, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var context = http.Session();
            var codes = await auth.ConfirmMfaEnrollmentAsync(context, request.Code, ct);
            var token = await sessions.RotateAsync(context.Session, ct);
            SessionCookies.Set(http.Response, token);
            http.User = PortalSessionHandler.Principal(context);
            CsrfMiddleware.Issue(http, antiforgery);
            return Results.Ok(new { recoveryCodes = codes });
        }).RequireAuthorization(Policies.PartialSession);

        me.MapPost("/mfa/recovery-codes", async (HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var context = http.Session();
            await auth.EnsureRecentAuthenticationAsync(context, ct);
            if (!context.User.MfaEnabled) return AuthEndpoints.Problem(409, "MFA_DISABLED", "Activa primero el segundo factor.");
            return Results.Ok(new { recoveryCodes = await auth.RegenerateRecoveryCodesAsync(context.User, ct) });
        }).RequireAuthorization(Policies.Session);

        me.MapDelete("/mfa", async (HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            await auth.DisableMfaAsync(http.Session(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Policies.Session);

        me.MapPost("/password", async (ChangePasswordRequest request, HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            await auth.ChangePasswordAsync(http.Session(), request.CurrentPassword, request.NewPassword, ct);
            return Results.NoContent();
        }).RequireAuthorization(Policies.Session);

        me.MapGet("/access", async (HttpContext http, RoleService roles, CancellationToken ct) =>
            Results.Ok(await roles.EffectiveAccessAsync(http.Actor(), http.Actor().UserId, null, null, ct))).RequireAuthorization(Policies.Session);

        me.MapGet("/external-identities", async (HttpContext http, IPortalDb db, CancellationToken ct) =>
            Results.Ok(await (from e in db.ExternalIdentities.AsNoTracking() join p in db.IdentityProviders.AsNoTracking() on e.ProviderId equals p.Id
                              where e.UserId == http.Session().User.Id
                              select new { provider = p.DisplayName, e.Issuer, e.LinkedAt, e.LastUsedAt }).ToListAsync(ct))).RequireAuthorization(Policies.Session);

        me.MapPost("/external-identities", async (LinkRequest request, HttpContext http, AuthService auth, FederationService federation, CancellationToken ct) =>
        {
            var context = http.Session();
            await auth.EnsureRecentAuthenticationAsync(context, ct);
            var url = await federation.BeginAsync(request.TenantKey, request.ProviderKey, ExternalMode.Link, context.User.Id, null, ct);
            return Results.Ok(new { url });
        }).RequireAuthorization(Policies.Session);
    }
}
