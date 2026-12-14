using Microsoft.AspNetCore.Antiforgery;
using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;

namespace Studio.Portal.Api.Endpoints;

public sealed record LoginRequest(string Email, string Password, string? TenantKey);
public sealed record MfaRequest(string? Code, string? RecoveryCode);
public sealed record LogoutRequest(bool Global);
public sealed record ReauthRequest(string? Password, string? Code);
public sealed record SwitchTenantRequest(string TenantKey);
public sealed record RecoveryRequest(string Email);
public sealed record RecoveryCompleteRequest(string Token, string Password);
public sealed record AcceptInvitationRequest(string Token, string? DisplayName, string Password);
public sealed record BootstrapRequest(string Token, string Email, string DisplayName, string Password);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("Autenticación").RequireRateLimiting("auth");

        auth.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
        {
            CsrfMiddleware.Issue(http, antiforgery);
            return Results.NoContent();
        }).AllowAnonymous();

        auth.MapPost("/login", async (LoginRequest request, HttpContext http, AuthService service, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var result = await service.LoginAsync(request.Email, request.Password, request.TenantKey, ct);
            return await ToResponseAsync(result, http, antiforgery);
        }).AllowAnonymous();

        auth.MapPost("/mfa", async (MfaRequest request, HttpContext http, AuthService service, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            if (!http.Request.Cookies.TryGetValue(SessionCookies.MfaChallengeCookie, out var challenge))
                return Problem(400, "MFA_CHALLENGE_MISSING", "El desafío venció. Inicia sesión de nuevo.");
            var result = await service.VerifyMfaAsync(challenge, request.Code, request.RecoveryCode, ct);
            if (result.Outcome == LoginOutcome.Success) SessionCookies.ClearChallenge(http.Response);
            return await ToResponseAsync(result, http, antiforgery);
        }).AllowAnonymous();

        auth.MapPost("/mfa/session", async (MfaRequest request, HttpContext http, AuthService service, SessionService sessions, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var context = http.Session();
            await service.CompleteSessionMfaAsync(context, request.Code, request.RecoveryCode, ct);
            var token = await sessions.RotateAsync(context.Session, ct);
            SessionCookies.Set(http.Response, token);
            http.User = PortalSessionHandler.Principal(context);
            CsrfMiddleware.Issue(http, antiforgery);
            return Results.NoContent();
        }).RequireAuthorization(Policies.PartialSession);

        auth.MapPost("/logout", async (LogoutRequest? request, HttpContext http, AuthService service, CancellationToken ct) =>
        {
            await service.LogoutAsync(http.Session(), request?.Global ?? false, ct);
            SessionCookies.Clear(http.Response);
            return Results.NoContent();
        }).RequireAuthorization(Policies.PartialSession);

        auth.MapPost("/reauthenticate", async (ReauthRequest request, HttpContext http, AuthService service, CancellationToken ct) =>
        {
            await service.ReauthenticateAsync(http.Session(), request.Password ?? "", request.Code, ct);
            return Results.NoContent();
        }).RequireAuthorization(Policies.Session);

        auth.MapPost("/switch-tenant", async (SwitchTenantRequest request, HttpContext http, AuthService service, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var context = http.Session();
            var token = await service.SwitchTenantAsync(context, request.TenantKey, ct);
            SessionCookies.Set(http.Response, token);
            http.User = PortalSessionHandler.Principal(context);
            CsrfMiddleware.Issue(http, antiforgery);
            return Results.NoContent();
        }).RequireAuthorization(Policies.Session);

        auth.MapPost("/recovery", async (RecoveryRequest request, AuthService service, CancellationToken ct) =>
        {
            await service.RequestRecoveryAsync(request.Email, ct);
            return Results.Accepted(value: new { message = "Si el correo corresponde a una cuenta activa, recibirás un enlace para restablecer la contraseña." });
        }).AllowAnonymous();

        auth.MapPost("/recovery/complete", async (RecoveryCompleteRequest request, AuthService service, CancellationToken ct) =>
        {
            await service.CompleteRecoveryAsync(request.Token, request.Password, ct);
            return Results.NoContent();
        }).AllowAnonymous();

        auth.MapPost("/invitations/accept", async (AcceptInvitationRequest request, AuthService service, CancellationToken ct) =>
        {
            await service.AcceptInvitationAsync(request.Token, request.DisplayName, request.Password, ct);
            return Results.NoContent();
        }).AllowAnonymous();

        auth.MapGet("/providers", async (string? tenant, string? email, FederationService federation, CancellationToken ct) =>
            Results.Ok(await federation.LoginOptionsAsync(tenant, email?.Split('@').LastOrDefault(), ct))).AllowAnonymous();

        auth.MapGet("/external/{tenantKey}/{providerKey}", async (string tenantKey, string providerKey, string? invitation, FederationService federation, CancellationToken ct) =>
        {
            var mode = string.IsNullOrEmpty(invitation) ? ExternalMode.Login : ExternalMode.Invitation;
            var url = await federation.BeginAsync(tenantKey, providerKey, mode, null, invitation, ct);
            return Results.Redirect(url.ToString());
        }).AllowAnonymous();

        auth.MapGet("/external/callback", async (string? state, string? code, string? error, HttpContext http, FederationService federation, CancellationToken ct) =>
        {
            if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(state) || string.IsNullOrEmpty(code))
                return Results.Redirect("/login?error=external");
            try
            {
                var result = await federation.CompleteAsync(state, code, ct);
                if (result.SessionToken is { } token) SessionCookies.Set(http.Response, token);
                return Results.Redirect(result.MfaEnrollmentRequired ? "/seguridad/mfa" : "/inicio");
            }
            catch (AppException ex)
            {
                return Results.Redirect("/login?error=" + Uri.EscapeDataString(ex.Code));
            }
        }).AllowAnonymous();

        app.MapPost("/api/v1/setup/bootstrap", async (BootstrapRequest request, AuthService service, CancellationToken ct) =>
        {
            await service.CompleteBootstrapAsync(request.Token, request.Email, request.DisplayName, request.Password, ct);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("auth").WithTags("Instalación");
    }

    private static Task<IResult> ToResponseAsync(LoginResult result, HttpContext http, IAntiforgery antiforgery)
    {
        switch (result.Outcome)
        {
            case LoginOutcome.Success:
                SessionCookies.Set(http.Response, result.SessionToken!);
                // El cliente debe pedir un token CSRF nuevo (GET /auth/csrf): el anterior estaba ligado a la identidad anónima.
                return Task.FromResult(Results.Ok(new { status = result.MfaEnrollmentRequired ? "mfa_enrollment_required" : "ok" }));
            case LoginOutcome.MfaRequired:
                SessionCookies.SetChallenge(http.Response, result.ChallengeToken!);
                return Task.FromResult(Results.Ok(new { status = "mfa_required" }));
            case LoginOutcome.Locked:
                return Task.FromResult(Problem(429, "ACCOUNT_LOCKED", "Demasiados intentos fallidos. Intenta de nuevo más tarde o recupera tu acceso."));
            default:
                return Task.FromResult(Problem(401, "INVALID_CREDENTIALS", AuthService.GenericLoginFailureMessage));
        }
    }

    public static IResult Problem(int status, string code, string title) =>
        Results.Json(new { type = "about:blank", title, status, code }, statusCode: status);
}
