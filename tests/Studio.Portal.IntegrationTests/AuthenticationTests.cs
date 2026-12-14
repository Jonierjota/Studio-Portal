using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Persistence;

namespace Studio.Portal.IntegrationTests;

/// <summary>Autenticación local: bloqueo, recuperación, MFA, revocación, suspensión, política, CSRF y federación.</summary>
[Collection(PortalCollection.Name)]
public sealed class AuthenticationTests(PortalFixture f)
{
    private async Task<HttpResponseMessage> RawLoginAsync(HttpClient client, string email, string password)
    {
        await client.GetAsync("/api/v1/auth/csrf");
        return await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, tenantKey = (string?)null });
    }

    [Fact]
    public async Task Bloqueo_tras_intentos_fallidos_con_mensaje_generico()
    {
        const string email = "bloqueo@portal.test";
        await f.CreateUserAsync(email, ("demo-a", RoleTemplates.BusinessUser));
        var (client, _) = f.NewClient();
        var unknown = await RawLoginAsync(client, "no-existe@portal.test", "cualquier-clave-larga-123");
        var wrong = await RawLoginAsync(client, email, "clave-incorrecta-larga-123");
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        // Mismo mensaje para usuario inexistente y contraseña errada (sin enumeración).
        Assert.Equal((await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString(),
                     (await wrong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        for (var i = 0; i < 4; i++) await RawLoginAsync(client, email, "clave-incorrecta-larga-123");
        var locked = await RawLoginAsync(client, email, PortalFixture.Password);
        Assert.Equal((HttpStatusCode)429, locked.StatusCode);

        f.Portal.Time.Advance(TimeSpan.FromMinutes(16));
        var ok = await RawLoginAsync(client, email, PortalFixture.Password);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Recuperacion_de_un_solo_uso_revoca_sesiones()
    {
        const string email = "recupera@portal.test";
        await f.CreateUserAsync(email, ("demo-a", RoleTemplates.BusinessUser));
        var before = await f.LoginAsync(email);
        var (client, _) = f.NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/v1/auth/recovery", new { email })).StatusCode);
        // Respuesta idéntica para un correo inexistente.
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/v1/auth/recovery", new { email = "nadie@portal.test" })).StatusCode);
        var token = f.Portal.Emails.LastLinkToken(email, "/recuperar#token=");
        const string newPassword = "Nueva-clave-de-prueba-2026";
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/recovery/complete", new { token, password = newPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/auth/recovery/complete", new { token, password = "Otra-clave-de-prueba-2026" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await before.Client.GetAsync("/api/v1/me")).StatusCode);
        await f.LoginAsync(email, newPassword);
    }

    [Fact]
    public async Task Mfa_con_totp_sin_reutilizacion_y_codigos_de_recuperacion_de_un_uso()
    {
        const string email = "mfa@portal.test";
        await f.CreateUserAsync(email, ("demo-a", RoleTemplates.BusinessUser));
        var session = await f.LoginAsync(email);
        var enroll = await session.Client.PostAsync("/api/v1/me/mfa/enroll", null);
        var secret = (await enroll.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
        f.RememberMfaSecret(email, secret);
        var confirm = await session.Client.PostAsJsonAsync("/api/v1/me/mfa/confirm", new { code = f.NextCode(email) });
        var recoveryCodes = (await confirm.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recoveryCodes").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(10, recoveryCodes.Count);

        var (client, _) = f.NewClient();
        var login = await RawLoginAsync(client, email, PortalFixture.Password);
        Assert.Equal("mfa_required", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        // Con el desafío pendiente no hay acceso.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/home/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/mfa", new { code = "000000" })).StatusCode);
        var code = f.NextCode(email);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/mfa", new { code })).StatusCode);

        // El mismo código no sirve en otro inicio de sesión.
        var (other, _) = f.NewClient();
        await RawLoginAsync(other, email, PortalFixture.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsJsonAsync("/api/v1/auth/mfa", new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsJsonAsync("/api/v1/auth/mfa", new { recoveryCode = recoveryCodes[0] })).StatusCode);
        var (third, _) = f.NewClient();
        await RawLoginAsync(third, email, PortalFixture.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await third.PostAsJsonAsync("/api/v1/auth/mfa", new { recoveryCode = recoveryCodes[0] })).StatusCode);
    }

    [Fact]
    public async Task Cierre_global_revoca_sesiones_y_tokens_de_aplicaciones()
    {
        const string email = "revoca@portal.test";
        await f.CreateUserAsync(email, ("demo-a", RoleTemplates.BusinessUser));
        var first = await f.LoginAsync(email);
        var second = await f.LoginAsync(email);
        var tokens = await f.SignInToAppAsync(first, "ref-forms");
        Assert.True((await f.RefreshAsync("ref-forms", tokens.RefreshToken!)).IsSuccessStatusCode);

        var sessions = await second.GetJsonAsync("/api/v1/me/sessions");
        Assert.Equal(2, sessions.GetArrayLength());
        var logout = await second.Client.PostAsJsonAsync("/api/v1/auth/logout", new { global = true });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.Client.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.Client.GetAsync("/api/v1/me")).StatusCode);
        Assert.False((await f.RefreshAsync("ref-forms", tokens.RefreshToken!)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Suspension_del_tenant_corta_el_acceso_y_los_tokens()
    {
        var tenantId = await f.CreateTenantAsync("suspendible", "studio-forms");
        await f.Portal.DbAsync(async db =>
        {
            var a = await db.Publications.FirstAsync(x => x.ResourceKey == "solicitud-vacaciones");
            return a.Id;
        });
        const string email = "suspendible@portal.test";
        await f.CreateUserAsync(email, ("suspendible", RoleTemplates.BusinessUser));
        var user = await f.LoginAsync(email, tenant: "suspendible");
        var tokens = await f.SignInToAppAsync(user, "ref-forms");

        var platform = await f.PlatformAdminAsync();
        await platform.ReauthenticateAsync();
        var suspend = await platform.Client.PostAsJsonAsync($"/api/v1/platform/tenants/{tenantId}/status", new { active = false, reason = "Prueba" });
        Assert.True(suspend.IsSuccessStatusCode, await suspend.Content.ReadAsStringAsync());

        var me = await user.GetJsonAsync("/api/v1/me");
        Assert.Equal(JsonValueKind.Null, me.GetProperty("activeTenant").ValueKind);
        Assert.False((await user.Client.GetAsync("/api/v1/home/apps")).IsSuccessStatusCode);
        Assert.False((await f.RefreshAsync("ref-forms", tokens.RefreshToken!)).IsSuccessStatusCode);
        var (client, _) = f.NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = PortalFixture.Password, tenantKey = "suspendible" });
        await client.GetAsync("/api/v1/auth/csrf");
        Assert.False((await client.PostAsJsonAsync("/api/v1/auth/switch-tenant", new { tenantKey = "suspendible" })).IsSuccessStatusCode);
        _ = login;
    }

    [Fact]
    public async Task Politica_del_tenant_solo_refuerza_la_base_y_respeta_limites()
    {
        var admin = await f.LoginAsync("admin-a@demo.local", tenant: "demo-a");
        await admin.ReauthenticateAsync();
        var weaker = await admin.Client.PutAsJsonAsync("/api/v1/admin/policy", new { settings = new { passwordMinLength = 12 }, reason = "Prueba" });
        Assert.Equal(HttpStatusCode.BadRequest, weaker.StatusCode);
        var outOfLimits = await admin.Client.PutAsJsonAsync("/api/v1/admin/policy", new { settings = new { maxConcurrentSessions = 500 }, reason = "Prueba" });
        Assert.Equal(HttpStatusCode.BadRequest, outOfLimits.StatusCode);
        var stronger = await admin.Client.PutAsJsonAsync("/api/v1/admin/policy", new { settings = new { passwordMinLength = 16 }, reason = "Reforzar" });
        Assert.True(stronger.IsSuccessStatusCode, await stronger.Content.ReadAsStringAsync());
        // La empresa no gestiona la política de plataforma.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.GetAsync("/api/v1/platform/policy")).StatusCode);
    }

    [Fact]
    public async Task Peticiones_mutantes_sin_token_csrf_se_rechazan()
    {
        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/switch-tenant") { Content = JsonContent.Create(new { tenantKey = "demo-b" }) };
        request.Headers.Add("X-XSRF-TOKEN", "falso");
        Assert.Equal(HttpStatusCode.BadRequest, (await ana.Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Identidad_social_con_el_mismo_correo_no_hereda_la_cuenta_local()
    {
        const string email = "social@demo.local";
        var local = await f.CreateUserAsync(email, ("demo-a", RoleTemplates.BusinessUser));
        await f.Portal.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PortalDbContext>();
            var a = await db.Tenants.SingleAsync(x => x.Key == "demo-a");
            if (!await db.TenantDomains.AnyAsync(x => x.TenantId == a.Id && x.Domain == "demo.local"))
                db.TenantDomains.Add(new TenantDomain { TenantId = a.Id, Domain = "demo.local", Verified = true });
            db.IdentityProviders.Add(new IdentityProviderConfig
            {
                TenantId = a.Id, Key = "google", DisplayName = "Google", Kind = IdentityProviderKind.Google, Status = IdentityProviderStatus.Active,
                Authority = "https://idp.test", ClientId = "cliente", Provisioning = ProvisioningMode.VerifiedDomain, CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        });
        f.Portal.ExternalIdp.NextClaims = new("https://idp.test", "sujeto-social-1", email, true, "Social", [], [], null);

        var client = f.AnonymousClient();
        var begin = await client.GetAsync("/api/v1/auth/external/demo-a/google");
        Assert.Equal(HttpStatusCode.Redirect, begin.StatusCode);
        var state = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(begin.Headers.Location!.Query)["state"].ToString();
        var callback = await client.GetAsync($"/api/v1/auth/external/callback?state={Uri.EscapeDataString(state)}&code=abc");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.StartsWith("/login?error=", callback.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.False(callback.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("__Host-portal-session=", StringComparison.Ordinal) && !c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)));
        Assert.False(await f.Portal.DbAsync(db => db.ExternalIdentities.AnyAsync(x => x.UserId == local.Id)));
        // El estado es de un solo uso.
        var replay = await client.GetAsync($"/api/v1/auth/external/callback?state={Uri.EscapeDataString(state)}&code=abc");
        Assert.Contains("error=", replay.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }
}
