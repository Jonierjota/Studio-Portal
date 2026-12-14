using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Studio.Portal.Application.Security;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Persistence;

namespace Studio.Portal.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class PortalCollection : ICollectionFixture<PortalFixture>
{
    public const string Name = "portal";
}

/// <summary>
/// Un portal (TestServer + base PostgreSQL propia) compartido por todas las pruebas de integración.
/// Siembra los datos ficticios de desarrollo y acepta las invitaciones con una contraseña de prueba.
/// </summary>
public sealed class PortalFixture : IAsyncLifetime
{
    public const string Password = "Prueba-de-integracion-2026";
    public const string FormsOrigin = "https://forms.test";
    public const string BiOrigin = "https://bi.test";

    public PortalFactory Portal { get; } = new();
    public Dictionary<string, string> ClientSecrets { get; } = new();
    private readonly Dictionary<string, string> mfaSecrets = new(StringComparer.OrdinalIgnoreCase);

    public async Task InitializeAsync()
    {
        await Portal.InitializeAsync();
        var output = await Portal.WithScopeAsync(sp => sp.GetRequiredService<DemoSeeder>().SeedAsync(FormsOrigin, BiOrigin, CancellationToken.None));
        foreach (var line in output.Lines)
        {
            var text = line.Trim();
            var tokenIndex = text.IndexOf("#token=", StringComparison.Ordinal);
            if (tokenIndex > 0)
            {
                await AcceptInvitationAsync(text[(tokenIndex + 7)..]);
                continue;
            }
            var parts = text.Split(": ", 2);
            if (parts.Length == 2 && parts[0] is "ref-forms" or "ref-bi" or "forms-publisher") ClientSecrets[parts[0]] = parts[1];
        }
    }

    public Task DisposeAsync() => Portal.DisposeAsync();

    public async Task AcceptInvitationAsync(string token, string password = Password)
    {
        var (client, _) = NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        var response = await client.PostAsJsonAsync("/api/v1/auth/invitations/accept", new { token, password });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public (HttpClient Client, CookieAndCsrfHandler Handler) NewClient()
    {
        var handler = new CookieAndCsrfHandler();
        return (Portal.CreateDefaultClient(new Uri("https://localhost"), handler), handler);
    }

    /// <summary>Inicia sesión; si la política exige MFA, inscribe o usa el TOTP del usuario.</summary>
    public async Task<UserSession> LoginAsync(string email, string password = Password, string? tenant = null)
    {
        var (client, handler) = NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, tenantKey = tenant });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Login {email}: {(int)response.StatusCode} {body}");
        var status = JsonDocument.Parse(body).RootElement.GetProperty("status").GetString();
        if (status == "mfa_required")
        {
            response = await client.PostAsJsonAsync("/api/v1/auth/mfa", new { code = NextCode(email) });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            status = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString();
        }
        await client.GetAsync("/api/v1/auth/csrf");
        var session = new UserSession(this, client, handler, email);
        if (status == "mfa_enrollment_required") await session.EnrollMfaAsync();
        return session;
    }

    public void RememberMfaSecret(string email, string secret) => mfaSecrets[email] = secret;

    public string? TryNextCode(string email) => mfaSecrets.ContainsKey(email) ? NextCode(email) : null;

    /// <summary>Avanza el reloj una ventana TOTP y genera el código vigente (los códigos no se reutilizan).</summary>
    public string NextCode(string email)
    {
        Portal.Time.Advance(TimeSpan.FromSeconds(30));
        var secret = Base32.Decode(mfaSecrets[email]);
        return Totp.Compute(secret, Totp.CurrentStep(Portal.Time.GetUtcNow()));
    }

    /// <summary>Crea un usuario activo con contraseña conocida, miembro de los tenants indicados con un rol.</summary>
    public async Task<PortalUser> CreateUserAsync(string email, params (string Tenant, string Role)[] memberships)
    {
        return await Portal.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PortalDbContext>();
            var hashing = sp.GetRequiredService<PasswordHashing>();
            var now = Portal.Time.GetUtcNow();
            var user = new PortalUser { Email = email, DisplayName = email.Split('@')[0], EmailVerified = true, CreatedAt = now };
            user.PasswordHash = hashing.Hash(user, Password);
            db.Users.Add(user);
            foreach (var (tenantKey, roleKey) in memberships)
            {
                var tenant = await db.Tenants.SingleAsync(x => x.Key == tenantKey);
                var membership = new Membership { TenantId = tenant.Id, UserId = user.Id, Status = MembershipStatus.Active, CreatedAt = now };
                db.Memberships.Add(membership);
                var role = await db.Roles.SingleAsync(x => x.TenantId == tenant.Id && x.Key == roleKey);
                db.RoleAssignments.Add(new RoleAssignment { TenantId = tenant.Id, RoleId = role.Id, MembershipId = membership.Id, CreatedAt = now, CreatedBy = "test" });
            }
            await db.SaveChangesAsync();
            return user;
        });
    }

    /// <summary>Crea un tenant aislado (con roles de plantilla) para pruebas que lo modifican.</summary>
    public async Task<Guid> CreateTenantAsync(string key, params string[] products)
    {
        return await Portal.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PortalDbContext>();
            var tenant = new Tenant { Key = key, Name = "Tenant " + key, CreatedAt = Portal.Time.GetUtcNow() };
            db.Tenants.Add(tenant);
            foreach (var env in new[] { "dev", "test", "prod" }) db.TenantEnvironments.Add(new TenantEnvironment { TenantId = tenant.Id, Key = env, Name = env });
            foreach (var product in products) db.TenantProducts.Add(new TenantProduct { TenantId = tenant.Id, ProductKey = product, Enabled = true, UpdatedAt = Portal.Time.GetUtcNow() });
            sp.GetRequiredService<TenantService>().SeedRoles(tenant.Id);
            await db.SaveChangesAsync();
            return tenant.Id;
        });
    }

    private UserSession? platformAdmin;

    /// <summary>Primer administrador de plataforma creado con el token de instalación de un solo uso.</summary>
    public async Task<UserSession> PlatformAdminAsync()
    {
        if (platformAdmin is not null) return platformAdmin;
        const string email = "plataforma@portal.test";
        var token = await Portal.WithScopeAsync(sp => sp.GetRequiredService<AuthService>().CreateBootstrapTokenAsync(CancellationToken.None));
        var (client, _) = NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        var response = await client.PostAsJsonAsync("/api/v1/setup/bootstrap", new { token, email, displayName = "Plataforma", password = Password });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        // El mismo token no sirve dos veces.
        var again = await client.PostAsJsonAsync("/api/v1/setup/bootstrap", new { token, email = "otro@portal.test", displayName = "Otro", password = Password });
        Assert.False(again.IsSuccessStatusCode);
        platformAdmin = await LoginAsync(email);
        return platformAdmin;
    }

    // ---------- OIDC ----------

    public HttpClient AnonymousClient() => Portal.CreateDefaultClient(new Uri("https://localhost"));

    /// <summary>Authorization Code + PKCE con la sesión del portal (sin volver a pedir credenciales).</summary>
    public async Task<HttpResponseMessage> AuthorizeAsync(UserSession session, string clientId, string scope, string verifier)
    {
        var origin = clientId == "ref-bi" ? BiOrigin : FormsOrigin;
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var url = QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = clientId, ["redirect_uri"] = origin + "/signin-oidc", ["response_type"] = "code",
            ["scope"] = "openid profile email offline_access " + scope, ["state"] = "s-" + Guid.NewGuid().ToString("N"), ["nonce"] = "n-" + Guid.NewGuid().ToString("N"),
            ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
        });
        return await session.Client.GetAsync(url);
    }

    public async Task<TokenSet> SignInToAppAsync(UserSession session, string clientId)
    {
        var scope = clientId == "ref-bi" ? "bi.api" : "forms.api";
        var verifier = Tokens.New(48);
        var response = await AuthorizeAsync(session, clientId, scope, verifier);
        Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"authorize: {(int)response.StatusCode} {response.Headers.Location} {await response.Content.ReadAsStringAsync()}");
        var location = response.Headers.Location!;
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.True(query.ContainsKey("code"), "Sin código: " + location);
        var origin = clientId == "ref-bi" ? BiOrigin : FormsOrigin;
        var token = await TokenRequestAsync(new()
        {
            ["grant_type"] = "authorization_code", ["code"] = query["code"].ToString(), ["redirect_uri"] = origin + "/signin-oidc",
            ["client_id"] = clientId, ["client_secret"] = ClientSecrets[clientId], ["code_verifier"] = verifier
        });
        Assert.True(token.IsSuccessStatusCode, await token.Content.ReadAsStringAsync());
        var json = await token.Content.ReadFromJsonAsync<JsonElement>();
        return new TokenSet(json.GetProperty("access_token").GetString()!, json.TryGetProperty("refresh_token", out var r) ? r.GetString() : null);
    }

    public Task<HttpResponseMessage> RefreshAsync(string clientId, string refreshToken) => TokenRequestAsync(new()
    {
        ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["client_id"] = clientId, ["client_secret"] = ClientSecrets[clientId]
    });

    public async Task<string> ServiceTokenAsync(string clientId = "forms-publisher")
    {
        var response = await TokenRequestAsync(new()
        {
            ["grant_type"] = "client_credentials", ["client_id"] = clientId, ["client_secret"] = ClientSecrets[clientId], ["scope"] = "portal.publications"
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
    }

    public Task<HttpResponseMessage> TokenRequestAsync(Dictionary<string, string> form) =>
        AnonymousClient().PostAsync("/connect/token", new FormUrlEncodedContent(form));

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static JsonElement JwtPayload(string jwt)
    {
        var part = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        part = part.PadRight(part.Length + (4 - part.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(part)).RootElement;
    }

    public static IEnumerable<string> Values(JsonElement element, string name) =>
        !element.TryGetProperty(name, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(x => x.GetString()!) : [value.GetString()!];
}

public sealed record TokenSet(string AccessToken, string? RefreshToken);

public sealed class UserSession(PortalFixture fixture, HttpClient client, CookieAndCsrfHandler handler, string email)
{
    public HttpClient Client { get; } = client;
    public CookieAndCsrfHandler Handler { get; } = handler;
    public string Email { get; } = email;

    public async Task EnrollMfaAsync()
    {
        var enroll = await Client.PostAsync("/api/v1/me/mfa/enroll", null);
        Assert.True(enroll.IsSuccessStatusCode, await enroll.Content.ReadAsStringAsync());
        var secret = (await enroll.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
        fixture.RememberMfaSecret(Email, secret);
        var confirm = await Client.PostAsJsonAsync("/api/v1/me/mfa/confirm", new { code = fixture.NextCode(Email) });
        Assert.True(confirm.IsSuccessStatusCode, await confirm.Content.ReadAsStringAsync());
    }

    public async Task SwitchAsync(string tenant)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/auth/switch-tenant", new { tenantKey = tenant });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    public async Task<JsonElement> GetJsonAsync(string url)
    {
        var response = await Client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {url}: {(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    public async Task<List<JsonElement>> AppsAsync() => [.. (await GetJsonAsync("/api/v1/home/apps")).EnumerateArray()];

    public async Task ReauthenticateAsync()
    {
        var response = await Client.PostAsJsonAsync("/api/v1/auth/reauthenticate", new { password = PortalFixture.Password, code = fixture.TryNextCode(Email) });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }
}
