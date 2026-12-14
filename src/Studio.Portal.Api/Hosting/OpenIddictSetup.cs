using Microsoft.IdentityModel.Tokens;
using Studio.Portal.Infrastructure.Persistence;
using Studio.Portal.Infrastructure.Security;

namespace Studio.Portal.Api.Hosting;

public static class OpenIddictSetup
{
    public static IServiceCollection AddPortalOpenIddict(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection("Portal:Oidc").Get<OidcOptions>() ?? new OidcOptions();
        var issuer = options.Issuer ?? configuration["Portal:PublicOrigin"];

        services.AddOpenIddict()
            .AddCore(core => core.UseEntityFrameworkCore().UseDbContext<PortalDbContext>())
            .AddServer(server =>
            {
                server.SetAuthorizationEndpointUris("connect/authorize")
                      .SetTokenEndpointUris("connect/token")
                      .SetUserInfoEndpointUris("connect/userinfo")
                      .SetEndSessionEndpointUris("connect/endsession")
                      .SetIntrospectionEndpointUris("connect/introspect")
                      .SetRevocationEndpointUris("connect/revoke");
                if (!string.IsNullOrEmpty(issuer)) server.SetIssuer(new Uri(issuer));

                server.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange()
                      .AllowRefreshTokenFlow()
                      .AllowClientCredentialsFlow();
                server.RegisterScopes("openid", "profile", "email", "offline_access", PortalSeeder.PublicationsScope,
                    "forms.api", "bi.api", "brm.api", "workflow.api", "ia.api");
                server.RegisterClaims("sub", "name", "email", "tid", "sid", "perm", "amr");

                server.SetAccessTokenLifetime(TimeSpan.FromMinutes(options.AccessTokenMinutes))
                      .SetIdentityTokenLifetime(TimeSpan.FromMinutes(options.AccessTokenMinutes))
                      .SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2))
                      .SetRefreshTokenLifetime(TimeSpan.FromHours(options.RefreshTokenHours));

                // Las APIs de producto validan JWT firmados (RS256) con las llaves publicadas en JWKS.
                server.DisableAccessTokenEncryption();

                var signing = options.SigningKeyFiles;
                var encryption = options.EncryptionKeyFiles;
                if (signing.Count == 0 && options.DevelopmentKeyDirectory is { } dir && !environment.IsProduction())
                {
                    signing = [OidcKeys.EnsureDevelopmentKey(dir, "signing-dev-1")];
                    encryption = [OidcKeys.EnsureDevelopmentKey(dir, "encryption-dev-1")];
                }
                if (signing.Count == 0) throw new InvalidOperationException("Configure Portal:Oidc:SigningKeyFiles (llaves RSA en PEM, fuera del repositorio).");
                foreach (var key in OidcKeys.Load(signing)) server.AddSigningKey(key);
                foreach (var key in OidcKeys.Load(encryption)) server.AddEncryptionKey(key);

                var aspnet = server.UseAspNetCore()
                      .EnableAuthorizationEndpointPassthrough()
                      .EnableTokenEndpointPassthrough()
                      .EnableUserInfoEndpointPassthrough()
                      .EnableEndSessionEndpointPassthrough();
                if (environment.IsDevelopment()) aspnet.DisableTransportSecurityRequirement();
            })
            .AddValidation(validation =>
            {
                validation.UseLocalServer();
                validation.UseAspNetCore();
            });
        return services;
    }
}
