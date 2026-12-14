using System.Collections.Immutable;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;
using static OpenIddict.Abstractions.OpenIddictConstants;
using DomainPermissions = Studio.Portal.Domain.Permissions;

namespace Studio.Portal.Api.Endpoints;

/// <summary>
/// Servidor OIDC del portal (OpenIddict): Authorization Code + PKCE S256 para aplicaciones y client_credentials
/// para productos. El portal mantiene la sesión; cada aplicación recibe tokens con su propia audiencia.
/// </summary>
public static class OidcEndpoints
{
    public const string TenantClaim = "tid";
    public const string PermissionClaim = "perm";
    public const string SessionClaim = "sid";
    public const string ProductClaim = "product";

    public static void MapOidcEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapMethods("/connect/authorize", ["GET", "POST"], AuthorizeAsync).ExcludeFromDescription();
        app.MapPost("/connect/token", TokenAsync).ExcludeFromDescription();
        app.MapMethods("/connect/userinfo", ["GET", "POST"], (Delegate)UserInfoAsync).ExcludeFromDescription();
        app.MapMethods("/connect/endsession", ["GET", "POST"], EndSessionAsync).ExcludeFromDescription();
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext http, IPortalDb db, AccessService access, IAuditLog audit, IOpenIddictScopeManager scopes, CancellationToken ct)
    {
        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Solicitud OIDC no disponible.");
        var auth = await http.AuthenticateAsync(PortalSessionHandler.SchemeName);
        var session = auth.Succeeded ? http.Items[PortalSessionHandler.ContextKey] as SessionContext : null;
        var returnUrl = http.Request.PathBase + http.Request.Path + http.Request.QueryString;

        if (session is null || !session.Session.IsFullyAuthenticated || request.HasPromptValue(PromptValues.Login))
        {
            if (request.HasPromptValue(PromptValues.None)) return Forbid(Errors.LoginRequired, "Inicia sesión en el portal.");
            return Results.Redirect("/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
        }
        if (session.ActiveTenant is null)
        {
            if (request.HasPromptValue(PromptValues.None)) return Forbid(Errors.InteractionRequired, "Selecciona una organización.");
            return Results.Redirect("/organizacion?returnUrl=" + Uri.EscapeDataString(returnUrl));
        }

        var binding = await db.ServiceClients.AsNoTracking().SingleOrDefaultAsync(x => x.ClientId == request.ClientId && x.Kind == ServiceClientKind.ResourceApplication, ct);
        if (binding is null) return Forbid(Errors.UnauthorizedClient, "La aplicación no está registrada en el catálogo.");
        var productPermissions = await ProductPermissionsAsync(access, session.User.Id, session.ActiveTenant.Id, binding.ProductKey, ct);
        if (productPermissions is null)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, session.ActiveTenant.Id, session.User.Id, session.User.Email,
                ResourceType: "oidc-client", ResourceId: request.ClientId), ct);
            return Forbid(Errors.AccessDenied, "No tienes acceso a esta aplicación en la organización activa.");
        }

        var identity = await BuildIdentityAsync(session.User, session.Session.Id, session.ActiveTenant, productPermissions, session.Session.AuthMethods, request.GetScopes(), scopes, ct);
        return Results.SignIn(new ClaimsPrincipal(identity), null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> TokenAsync(HttpContext http, IPortalDb db, AccessService access, IOpenIddictScopeManager scopes, TimeProvider time, CancellationToken ct)
    {
        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Solicitud OIDC no disponible.");
        if (request.IsClientCredentialsGrantType())
        {
            var binding = await db.ServiceClients.AsNoTracking().SingleOrDefaultAsync(x => x.ClientId == request.ClientId, ct);
            if (binding is null) return Forbid(Errors.UnauthorizedClient, "El cliente no está vinculado a un producto.");
            var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
            identity.SetClaim(Claims.Subject, request.ClientId!).SetClaim(ProductClaim, binding.ProductKey);
            identity.SetScopes(request.GetScopes());
            identity.SetResources(await ToListAsync(scopes.ListResourcesAsync(identity.GetScopes(), ct)));
            identity.SetDestinations(_ => [Destinations.AccessToken]);
            return Results.SignIn(new ClaimsPrincipal(identity), null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            var principal = result.Principal ?? throw new InvalidOperationException("Principal ausente.");
            // Revalidación en cada canje: sesión del portal vigente, usuario, tenant, membresía y permisos actuales.
            var sessionId = Guid.TryParse(principal.GetClaim(SessionClaim), out var sid) ? sid : Guid.Empty;
            var userId = Guid.TryParse(principal.GetClaim(Claims.Subject), out var uid) ? uid : Guid.Empty;
            var portalSession = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sessionId && x.UserId == userId, ct);
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
            var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Key == principal.GetClaim(TenantClaim), ct);
            if (portalSession is null || !portalSession.IsActive(time.GetUtcNow()) || user is null || user.Status != UserStatus.Active
                || user.SecurityStamp != portalSession.UserSecurityStamp || tenant is null || tenant.Status != TenantStatus.Active
                // Al cambiar de organización la sesión deja de respaldar tokens emitidos para la anterior.
                || portalSession.ActiveTenantId != tenant.Id)
                return Forbid(Errors.InvalidGrant, "La sesión ya no es válida.");
            var clientId = request.ClientId;
            var binding = await db.ServiceClients.AsNoTracking().SingleOrDefaultAsync(x => x.ClientId == clientId, ct);
            var permissions = binding is null ? null : await ProductPermissionsAsync(access, user.Id, tenant.Id, binding.ProductKey, ct);
            if (permissions is null) return Forbid(Errors.InvalidGrant, "El acceso a la aplicación fue retirado.");
            var identity = await BuildIdentityAsync(user, portalSession.Id, tenant, permissions, portalSession.AuthMethods, principal.GetScopes(), scopes, ct);
            return Results.SignIn(new ClaimsPrincipal(identity), null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }
        return Forbid(Errors.UnsupportedGrantType, "Tipo de concesión no admitido.");
    }

    private static async Task<IResult> UserInfoAsync(HttpContext http)
    {
        var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var principal = result.Principal;
        if (principal is null) return Results.Challenge(authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        return Results.Ok(new Dictionary<string, object?>
        {
            [Claims.Subject] = principal.GetClaim(Claims.Subject),
            [Claims.Name] = principal.GetClaim(Claims.Name),
            [Claims.Email] = principal.GetClaim(Claims.Email),
            [TenantClaim] = principal.GetClaim(TenantClaim),
        });
    }

    /// <summary>Cierre iniciado por una aplicación: cierra la sesión del portal (SSO) y redirige a la URL registrada.</summary>
    private static async Task<IResult> EndSessionAsync(HttpContext http, AuthService auth, CancellationToken ct)
    {
        var result = await http.AuthenticateAsync(PortalSessionHandler.SchemeName);
        if (result.Succeeded && http.Items[PortalSessionHandler.ContextKey] is SessionContext session)
            await auth.LogoutAsync(session, global: false, ct);
        SessionCookies.Clear(http.Response);
        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/login" }, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    /// <summary>Permisos del usuario para el producto de la aplicación; null si no tiene ninguno o el producto no está habilitado.</summary>
    private static async Task<IReadOnlyList<string>?> ProductPermissionsAsync(AccessService access, Guid userId, Guid tenantId, string productKey, CancellationToken ct)
    {
        var all = await access.AnyScopePermissionsAsync(userId, tenantId, ct);
        var product = all.Where(code => DomainPermissions.Exists(code) && DomainPermissions.Get(code).ProductKey == productKey).OrderBy(x => x).ToList();
        return product.Count == 0 ? null : product;
    }

    private static async Task<ClaimsIdentity> BuildIdentityAsync(PortalUser user, Guid sessionId, Tenant tenant, IReadOnlyList<string> permissions, string methods,
        ImmutableArray<string> requestedScopes, IOpenIddictScopeManager scopes, CancellationToken ct)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id.ToString())
            .SetClaim(Claims.Email, user.Email)
            .SetClaim(Claims.Name, user.DisplayName)
            .SetClaim(TenantClaim, tenant.Key)
            .SetClaim(SessionClaim, sessionId.ToString());
        identity.SetClaims(PermissionClaim, [.. permissions]);
        identity.SetClaims("amr", [.. methods.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
        identity.SetScopes(requestedScopes);
        identity.SetResources(await ToListAsync(scopes.ListResourcesAsync(identity.GetScopes(), ct)));
        identity.SetDestinations(claim => claim.Type switch
        {
            Claims.Name or Claims.Email when identity.HasScope(Scopes.Profile) || identity.HasScope(Scopes.Email) => [Destinations.AccessToken, Destinations.IdentityToken],
            TenantClaim or SessionClaim => [Destinations.AccessToken, Destinations.IdentityToken],
            "amr" => [Destinations.IdentityToken],
            _ => [Destinations.AccessToken]
        });
        return identity;
    }

    private static IResult Forbid(string error, string description) =>
        Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
        }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

    private static async Task<ImmutableArray<string>> ToListAsync(IAsyncEnumerable<string> source)
    {
        var builder = ImmutableArray.CreateBuilder<string>();
        await foreach (var item in source) builder.Add(item);
        return builder.ToImmutable();
    }
}
