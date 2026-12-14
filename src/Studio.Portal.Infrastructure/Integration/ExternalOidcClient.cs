using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;

namespace Studio.Portal.Infrastructure.Integration;

/// <summary>
/// Cliente OIDC hacia proveedores externos (Entra ID, AD FS, Google, Microsoft u otro OIDC) usando el descubrimiento
/// y la validación de Microsoft.IdentityModel: firma por JWKS, emisor, audiencia, vigencia y nonce.
/// </summary>
public sealed class ExternalOidcClient(IHttpClientFactory factory, IMemoryCache cache) : IExternalOidcClient
{
    public const string ClientName = "external-idp";

    public async Task<Uri> BuildAuthorizeUrlAsync(IdentityProviderConfig provider, string clientSecret, string redirectUri, string state, string nonce, string codeChallenge, CancellationToken cancellationToken)
    {
        var config = await ConfigurationAsync(provider, cancellationToken);
        var query = new Dictionary<string, string>
        {
            ["client_id"] = provider.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["scope"] = provider.Scopes,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["response_mode"] = "query"
        };
        if (provider.RequiredAcr is not null) query["acr_values"] = provider.RequiredAcr;
        var separator = config.AuthorizationEndpoint.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return new Uri(config.AuthorizationEndpoint + separator + string.Join('&', query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}")));
    }

    public async Task<ExternalClaims> RedeemAsync(IdentityProviderConfig provider, string? clientSecret, string redirectUri, string code, string codeVerifier, string nonce, CancellationToken cancellationToken)
    {
        var config = await ConfigurationAsync(provider, cancellationToken);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = provider.ClientId,
            ["code_verifier"] = codeVerifier
        };
        if (!string.IsNullOrEmpty(clientSecret)) form["client_secret"] = clientSecret;
        using var response = await factory.CreateClient(ClientName).PostAsync(config.TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AppException(502, "IDP_TOKEN_ERROR", "El proveedor rechazó el intercambio del código.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var idToken = document.RootElement.TryGetProperty("id_token", out var value) ? value.GetString() : null;
        if (string.IsNullOrEmpty(idToken)) throw new AppException(502, "IDP_NO_ID_TOKEN", "El proveedor no devolvió un id_token.");

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = config.Issuer,
            ValidAudience = provider.ClientId,
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        });
        if (!result.IsValid) throw new AppException(401, "IDP_INVALID_TOKEN", "El token del proveedor no es válido.");
        var identity = result.ClaimsIdentity;
        if (identity.FindFirst("nonce")?.Value != nonce) throw new AppException(401, "IDP_INVALID_NONCE", "El nonce no coincide.");
        string? Get(string type) => identity.FindFirst(type)?.Value;
        var issuer = Get("iss") ?? config.Issuer;
        var subject = Get("sub") ?? Get(ClaimTypes.NameIdentifier) ?? throw new AppException(401, "IDP_NO_SUBJECT", "El token no tiene sujeto.");
        // Entra ID: el identificador estable de la persona es oid+tid; se usa como sujeto cuando existe.
        if (provider.Kind == IdentityProviderKind.EntraId && Get("oid") is { } oid) subject = oid;
        var emailVerified = provider.Kind == IdentityProviderKind.EntraId || string.Equals(Get("email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        return new ExternalClaims(issuer, subject, Get("email") ?? Get("preferred_username"), emailVerified, Get("name"),
            identity.FindAll("groups").Select(c => c.Value).ToList(), identity.FindAll("amr").Select(c => c.Value).ToList(), Get("acr"));
    }

    public async Task<string> TestAsync(IdentityProviderConfig provider, CancellationToken cancellationToken)
    {
        cache.Remove(CacheKey(provider));
        var config = await ConfigurationAsync(provider, cancellationToken);
        if (string.IsNullOrEmpty(config.AuthorizationEndpoint) || string.IsNullOrEmpty(config.TokenEndpoint)) return "Faltan endpoints en el descubrimiento.";
        if (config.SigningKeys.Count == 0) return "El proveedor no publica llaves de firma.";
        if (!config.CodeChallengeMethodsSupported.Contains("S256") && config.CodeChallengeMethodsSupported.Count > 0) return "El proveedor no admite PKCE S256.";
        return "ok";
    }

    private async Task<OpenIdConnectConfiguration> ConfigurationAsync(IdentityProviderConfig provider, CancellationToken cancellationToken) =>
        (await cache.GetOrCreateAsync(CacheKey(provider), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            var manager = new ConfigurationManager<OpenIdConnectConfiguration>(
                provider.Authority.TrimEnd('/') + "/.well-known/openid-configuration",
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever(factory.CreateClient(ClientName)) { RequireHttps = true });
            return await manager.GetConfigurationAsync(cancellationToken);
        }))!;

    private static string CacheKey(IdentityProviderConfig provider) => $"oidc:{provider.Id}:{provider.Authority}";
}

/// <summary>Verificación de contraseñas comprometidas con k-anonimato (solo se envían 5 caracteres del SHA-1).</summary>
public sealed class PwnedPasswordsChecker(IHttpClientFactory factory) : IBreachedPasswordChecker
{
    public const string ClientName = "pwned-passwords";

    public async Task<bool> IsCompromisedAsync(string password, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(password)));
        try
        {
            var body = await factory.CreateClient(ClientName).GetStringAsync("range/" + hash[..5], cancellationToken);
            var suffix = hash[5..];
            return body.Split('\n').Any(line => line.StartsWith(suffix, StringComparison.OrdinalIgnoreCase));
        }
        catch (HttpRequestException)
        {
            // Si el servicio no responde no se bloquea el cambio: la lista local sigue aplicando.
            return false;
        }
    }
}
