using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Studio.Portal.Application.Services;

namespace Studio.Portal.Api.Hosting;

/// <summary>
/// Esquema de autenticación del portal: la cookie HttpOnly solo contiene un identificador aleatorio; el estado
/// vive en el servidor y se valida en cada petición (usuario, tenant, membresía, inactividad y duración absoluta).
/// </summary>
public sealed class PortalSessionHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, SessionService sessions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "PortalSession";
    public const string CookieName = "__Host-portal-session";
    public const string ContextKey = "portal.session";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Context.Items.TryGetValue(ContextKey, out var cached) && cached is SessionContext existing) return Success(existing);
        if (!Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token)) return AuthenticateResult.NoResult();
        var session = await sessions.ValidateAsync(token, Context.RequestAborted);
        if (session is null)
        {
            SessionCookies.Clear(Response);
            return AuthenticateResult.Fail("Sesión no válida.");
        }
        Context.Items[ContextKey] = session;
        return Success(session);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Response.WriteAsJsonAsync(new { type = "about:blank", title = "Inicia sesión para continuar.", status = 401, code = "UNAUTHENTICATED" });
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        var session = Context.Items[ContextKey] as SessionContext;
        var code = session is { Session.IsFullyAuthenticated: false } ? "MFA_REQUIRED" : "FORBIDDEN";
        return Response.WriteAsJsonAsync(new { type = "about:blank", title = code == "MFA_REQUIRED" ? "Completa la verificación en dos pasos." : "No tienes permiso para esta operación.", status = 403, code });
    }

    private AuthenticateResult Success(SessionContext session) =>
        AuthenticateResult.Success(new AuthenticationTicket(Principal(session), SchemeName));

    public static ClaimsPrincipal Principal(SessionContext session)
    {
        var claims = new List<Claim>
        {
            new("sub", session.User.Id.ToString()),
            new("sid", session.Session.Id.ToString()),
            new("email", session.User.Email),
            new("name", session.User.DisplayName),
            new("amr", session.Session.AuthMethods),
            new("mfa_complete", session.Session.IsFullyAuthenticated ? "true" : "false"),
        };
        if (session.ActiveTenant is { } tenant) claims.Add(new Claim("tid", tenant.Key));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, "name", "role"));
    }
}

public static class SessionCookies
{
    public const string MfaChallengeCookie = "__Host-portal-mfa";

    public static void Set(HttpResponse response, string token) =>
        response.Cookies.Append(PortalSessionHandler.CookieName, token, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", IsEssential = true
            // Sin Expires: cookie de sesión del navegador; la vigencia real la controla el servidor.
        });

    public static void Clear(HttpResponse response) =>
        response.Cookies.Delete(PortalSessionHandler.CookieName, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/" });

    public static void SetChallenge(HttpResponse response, string token) =>
        response.Cookies.Append(MfaChallengeCookie, token, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromMinutes(5) });

    public static void ClearChallenge(HttpResponse response) =>
        response.Cookies.Delete(MfaChallengeCookie, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/" });
}

public static class HttpContextSessionExtensions
{
    public static SessionContext Session(this HttpContext context) =>
        context.Items[PortalSessionHandler.ContextKey] as SessionContext ?? throw new InvalidOperationException("No hay sesión autenticada.");

    public static Actor Actor(this HttpContext context)
    {
        var s = context.Session();
        return new Actor(s.User.Id, s.Session.Id, s.ActiveTenant?.Id, s.User.Email);
    }
}
