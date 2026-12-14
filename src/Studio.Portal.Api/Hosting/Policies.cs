using Microsoft.AspNetCore.Authorization;
using OpenIddict.Validation.AspNetCore;

namespace Studio.Portal.Api.Hosting;

public static class Policies
{
    /// <summary>Sesión completa (con el segundo factor si la política lo exige).</summary>
    public const string Session = "session";
    /// <summary>Sesión autenticada aunque falte inscribir o verificar el segundo factor.</summary>
    public const string PartialSession = "session-partial";
    /// <summary>Producto publicador autenticado con client_credentials y alcance portal.publications.</summary>
    public const string Publisher = "publisher";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(PartialSession, p => p.AddAuthenticationSchemes(PortalSessionHandler.SchemeName).RequireAuthenticatedUser());
        options.AddPolicy(Session, p => p.AddAuthenticationSchemes(PortalSessionHandler.SchemeName).RequireAuthenticatedUser().RequireClaim("mfa_complete", "true"));
        options.AddPolicy(Publisher, p => p.AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme).RequireAuthenticatedUser()
            .RequireAssertion(c => c.User.FindAll("scope").Any(s => s.Value.Split(' ').Contains("portal.publications"))
                                   || c.User.FindAll("oi_scp").Any(s => s.Value == "portal.publications")));
        options.FallbackPolicy = null;
    }
}
