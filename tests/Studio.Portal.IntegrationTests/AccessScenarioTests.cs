using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Persistence;
using Studio.Portal.SampleApp;

namespace Studio.Portal.IntegrationTests;

/// <summary>Escenarios de acceso del prompt maestro: tenants, roles, SSO y audiencias.</summary>
[Collection(PortalCollection.Name)]
public sealed class AccessScenarioTests(PortalFixture f)
{
    [Fact]
    public async Task Ana_en_dos_tenants_pierde_el_acceso_anterior_al_cambiar()
    {
        var ana = await f.LoginAsync("ana@demo.local");
        var me = await ana.GetJsonAsync("/api/v1/me");
        Assert.Equal(2, me.GetProperty("tenants").GetArrayLength());

        await ana.SwitchAsync("demo-a");
        var appsA = await ana.AppsAsync();
        var vacaciones = appsA.Single(x => x.GetProperty("resourceKey").GetString() == "solicitud-vacaciones");
        Assert.Contains(appsA, x => x.GetProperty("resourceKey").GetString() == "tablero-ventas");
        var launch = await ana.Client.PostAsync($"/api/v1/home/apps/{vacaciones.GetProperty("publicationId")}/launch", null);
        Assert.Equal(HttpStatusCode.OK, launch.StatusCode);
        var formsTokens = await f.SignInToAppAsync(ana, "ref-forms");
        Assert.Equal("demo-a", PortalFixture.JwtPayload(formsTokens.AccessToken).GetProperty("tid").GetString());

        await ana.SwitchAsync("demo-b");
        var appsB = await ana.AppsAsync();
        Assert.Single(appsB);
        Assert.Equal("tablero-ventas", appsB[0].GetProperty("resourceKey").GetString());
        // Acceso directo por API al recurso del tenant anterior: denegado.
        var direct = await ana.Client.PostAsync($"/api/v1/home/apps/{vacaciones.GetProperty("publicationId")}/launch", null);
        Assert.False(direct.IsSuccessStatusCode);
        // Forms no está habilitado ni asignado en B: la autorización OIDC se rechaza.
        var authorize = await f.AuthorizeAsync(ana, "ref-forms", "forms.api", Studio.Portal.Application.Security.Tokens.New(48));
        Assert.False(authorize.StatusCode == HttpStatusCode.Redirect && authorize.Headers.Location!.Query.Contains("code=", StringComparison.Ordinal));
        // El refresh token emitido para A deja de servir: la sesión ahora respalda B.
        var refresh = await f.RefreshAsync("ref-forms", formsTokens.RefreshToken!);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
    }

    [Fact]
    public async Task Disenador_sin_permiso_de_publicar_no_publica_y_usuario_final_no_abre_disenadores()
    {
        var diego = await f.LoginAsync("diego@demo.local");
        var tools = await diego.GetJsonAsync("/api/v1/home/tools");
        Assert.Contains(tools.EnumerateArray(), t => t.GetProperty("productKey").GetString() == "studio-forms");
        var publications = await diego.Client.GetAsync("/api/v1/admin/publications");
        Assert.Equal(HttpStatusCode.Forbidden, publications.StatusCode);
        var publicationId = await f.Portal.DbAsync(db => db.Publications.Where(x => x.ResourceKey == "solicitud-vacaciones").Select(x => x.Id).FirstAsync());
        var retire = await diego.Client.PostAsync($"/api/v1/admin/publications/{publicationId}/retire", null);
        Assert.Equal(HttpStatusCode.Forbidden, retire.StatusCode);
        var diegoToken = await f.SignInToAppAsync(diego, "ref-forms");
        var perms = PortalFixture.Values(PortalFixture.JwtPayload(diegoToken.AccessToken), "perm").ToList();
        Assert.Contains(Permissions.FormsDesign, perms);
        Assert.DoesNotContain(Permissions.FormsPublish, perms);

        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        var anaTools = await ana.GetJsonAsync("/api/v1/home/tools");
        Assert.Equal(0, anaTools.GetArrayLength());
        var anaToken = await f.SignInToAppAsync(ana, "ref-forms");

        // La API del diseñador (aplicación de referencia) exige forms.design incluso por URL directa.
        await using var designerApi = await SampleApiAsync("studio-forms-api", Permissions.FormsDesign);
        Assert.Equal(HttpStatusCode.Forbidden, (await CallAsync(designerApi, anaToken.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(designerApi, diegoToken.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Una_sesion_abre_dos_aplicaciones_y_cada_api_rechaza_el_token_de_la_otra()
    {
        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        var forms = await f.SignInToAppAsync(ana, "ref-forms");
        var bi = await f.SignInToAppAsync(ana, "ref-bi");
        Assert.Contains("studio-forms-api", PortalFixture.Values(PortalFixture.JwtPayload(forms.AccessToken), "aud"));
        Assert.Contains("studio-bi-api", PortalFixture.Values(PortalFixture.JwtPayload(bi.AccessToken), "aud"));

        await using var formsApi = await SampleApiAsync("studio-forms-api", Permissions.FormsSubmit);
        await using var biApi = await SampleApiAsync("studio-bi-api", Permissions.BiView);
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(formsApi, forms.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(biApi, bi.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallAsync(biApi, forms.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallAsync(formsApi, bi.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallAsync(biApi, null)).StatusCode);
    }

    [Fact]
    public async Task Administrador_de_tenant_no_modifica_otro_tenant()
    {
        var admin = await f.LoginAsync("admin-a@demo.local", tenant: "demo-a");
        var (anaInB, roleInB) = await f.Portal.DbAsync(async db =>
        {
            var b = await db.Tenants.SingleAsync(x => x.Key == "demo-b");
            var ana = await db.Users.SingleAsync(x => x.Email == "ana@demo.local");
            var membership = await db.Memberships.SingleAsync(x => x.TenantId == b.Id && x.UserId == ana.Id);
            var role = await db.Roles.SingleAsync(x => x.TenantId == b.Id && x.Key == "lector-tableros");
            return (membership.Id, role.Id);
        });
        var suspend = await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{anaInB}/status", new { status = "Suspended" });
        Assert.False(suspend.IsSuccessStatusCode);
        var assign = await admin.Client.PostAsJsonAsync("/api/v1/admin/assignments", new { membershipId = anaInB, roleId = roleInB, scopeType = "Tenant" });
        Assert.False(assign.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.GetAsync("/api/v1/platform/tenants")).StatusCode);
        var status = await f.Portal.DbAsync(db => db.Memberships.Where(x => x.Id == anaInB).Select(x => x.Status).SingleAsync());
        Assert.Equal(MembershipStatus.Active, status);
        // El administrador no recibe permisos de negocio.
        var me = await admin.GetJsonAsync("/api/v1/me");
        Assert.DoesNotContain(me.GetProperty("permissions").EnumerateArray(), p => p.GetString() == Permissions.FormsSubmit);
    }

    [Fact]
    public async Task La_base_impide_asignaciones_entre_tenants()
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => f.Portal.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PortalDbContext>();
            var a = await db.Tenants.SingleAsync(x => x.Key == "demo-a");
            var b = await db.Tenants.SingleAsync(x => x.Key == "demo-b");
            var membershipA = await db.Memberships.FirstAsync(x => x.TenantId == a.Id);
            var roleB = await db.Roles.FirstAsync(x => x.TenantId == b.Id);
            db.RoleAssignments.Add(new RoleAssignment { TenantId = a.Id, RoleId = roleB.Id, MembershipId = membershipA.Id, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = "test" });
            await db.SaveChangesAsync();
        }));
        Assert.Contains("foreign key", error.InnerException?.Message ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Administrador_no_se_eleva_ni_deja_el_tenant_sin_administradores()
    {
        var email = "admin-unico@portal.test";
        var tenantId = await f.CreateTenantAsync("solo-admin", "studio-bi");
        await f.CreateUserAsync(email, ("solo-admin", RoleTemplates.TenantAdmin));
        var admin = await f.LoginAsync(email, tenant: "solo-admin");
        var members = await admin.GetJsonAsync("/api/v1/admin/members");
        var self = members.EnumerateArray().Single();
        var suspend = await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{self.GetProperty("membershipId")}/status", new { status = "Suspended" });
        Assert.False(suspend.IsSuccessStatusCode);
        var assignmentId = self.GetProperty("assignments")[0].GetProperty("id").GetGuid();
        Assert.False((await admin.Client.DeleteAsync($"/api/v1/admin/assignments/{assignmentId}")).IsSuccessStatusCode);
        Assert.Equal(1, await f.Portal.DbAsync(db => db.RoleAssignments.CountAsync(x => x.TenantId == tenantId)));
    }

    // ---------- Aplicación de referencia (API de producto) ----------

    private async Task<WebApplication> SampleApiAsync(string audience, string permission)
    {
        var app = SampleProgram.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Portal:Authority"] = "https://localhost", ["Api:Audience"] = audience, ["Api:RequiredPermission"] = permission, ["Oidc:ClientId"] = "ref-test"
            });
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.BackchannelHttpHandler = f.Portal.Server.CreateHandler();
                // El portal de pruebas usa un reloj simulado: la vigencia se valida con ese mismo reloj.
                options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, _) =>
                {
                    var now = f.Portal.Time.GetUtcNow().UtcDateTime;
                    return (notBefore ?? DateTime.MinValue) <= now.AddSeconds(30) && expires > now.AddSeconds(-30);
                };
            });
        });
        await app.StartAsync();
        return app;
    }

    private static async Task<HttpResponseMessage> CallAsync(WebApplication app, string? token)
    {
        var client = app.GetTestClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/resource");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }
}
