using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Studio.Portal.Domain;

namespace Studio.Portal.IntegrationTests;

/// <summary>Administración de usuarios, roles, permisos y grupos (pantallas equivalentes a la configuración de SAC).</summary>
[Collection(PortalCollection.Name)]
public sealed class RbacAdministrationTests(PortalFixture f)
{
    private async Task<(UserSession Admin, Guid TenantId)> TenantWithAdminAsync(string key)
    {
        var tenantId = await f.CreateTenantAsync(key, "studio-bi", "studio-forms");
        await f.CreateUserAsync($"admin@{key}.test", (key, RoleTemplates.TenantAdmin));
        return (await f.LoginAsync($"admin@{key}.test", tenant: key), tenantId);
    }

    private static async Task<JsonElement> MemberAsync(UserSession admin, string email) =>
        (await admin.GetJsonAsync("/api/v1/admin/members")).EnumerateArray().Single(m => m.GetProperty("email").GetString() == email);

    private static async Task<Guid> RoleIdAsync(UserSession admin, string key) =>
        (await admin.GetJsonAsync("/api/v1/admin/roles")).EnumerateArray().Single(r => r.GetProperty("key").GetString() == key).GetProperty("id").GetGuid();

    [Fact]
    public async Task Administrador_define_los_roles_de_un_usuario_y_conserva_los_acotados()
    {
        var (admin, _) = await TenantWithAdminAsync("rbac-roles");
        await f.CreateUserAsync("lucia@rbac-roles.test", ("rbac-roles", RoleTemplates.BusinessUser));
        var lucia = await MemberAsync(admin, "lucia@rbac-roles.test");
        var membershipId = lucia.GetProperty("membershipId").GetGuid();
        var designer = await RoleIdAsync(admin, RoleTemplates.Designer);
        var publisher = await RoleIdAsync(admin, RoleTemplates.Publisher);

        // Alcance enviado como texto, igual que el cliente Angular.
        var scoped = await admin.Client.PostAsJsonAsync("/api/v1/admin/assignments", new { membershipId, roleId = designer, scopeType = "Environment", scopeKey = "prod" });
        Assert.True(scoped.IsSuccessStatusCode, await scoped.Content.ReadAsStringAsync());

        var set = await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{membershipId}/roles", new { roleIds = new[] { designer, publisher } });
        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);

        var after = (await MemberAsync(admin, "lucia@rbac-roles.test")).GetProperty("assignments").EnumerateArray()
            .Select(a => $"{a.GetProperty("roleKey").GetString()}|{a.GetProperty("scopeType").GetString()}|{a.GetProperty("scopeKey").GetString()}").OrderBy(x => x).ToList();
        Assert.Equal(["designer|Environment|prod", "designer|Tenant|*", "publisher|Tenant|*"], after);

        var access = await admin.GetJsonAsync($"/api/v1/admin/access/{lucia.GetProperty("userId")}?permission={Permissions.BiDesign}&environment=prod");
        Assert.True(access.GetProperty("check").GetProperty("allowed").GetBoolean());
        Assert.Contains(access.GetProperty("grants").EnumerateArray(), g => g.GetProperty("scopeType").GetString() == "Environment");
        Assert.DoesNotContain(access.GetProperty("grants").EnumerateArray(), g => g.GetProperty("roleKey").GetString() == RoleTemplates.BusinessUser);
    }

    [Fact]
    public async Task Nadie_cambia_sus_propios_roles_ni_otorga_lo_que_no_tiene()
    {
        var (admin, tenantId) = await TenantWithAdminAsync("rbac-self");
        var self = await MemberAsync(admin, "admin@rbac-self.test");
        var auditor = await RoleIdAsync(admin, RoleTemplates.Auditor);
        var own = await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{self.GetProperty("membershipId")}/roles", new { roleIds = new[] { auditor } });
        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);

        // Tampoco otorga a otros permisos administrativos que no tiene (el administrador de tenant no tiene portal.audit.export).
        await f.CreateUserAsync("auditada@rbac-self.test", ("rbac-self", RoleTemplates.BusinessUser));
        var auditada = await MemberAsync(admin, "auditada@rbac-self.test");
        var grantAudit = await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{auditada.GetProperty("membershipId")}/roles", new { roleIds = new[] { auditor } });
        Assert.Equal(HttpStatusCode.Forbidden, grantAudit.StatusCode);

        // Un administrador sin portal.security.manage no puede otorgarlo, ni siquiera en bloque.
        var limitedRole = await admin.Client.PostAsJsonAsync("/api/v1/admin/roles", new
        {
            key = "gestor-usuarios", name = "Gestor de usuarios", description = (string?)null, isActive = true,
            permissions = new[] { Permissions.UsersManage, Permissions.RolesManage },
        });
        Assert.True(limitedRole.IsSuccessStatusCode, await limitedRole.Content.ReadAsStringAsync());
        await f.CreateUserAsync("gestor@rbac-self.test", ("rbac-self", "gestor-usuarios"));
        await f.CreateUserAsync("otro@rbac-self.test", ("rbac-self", RoleTemplates.BusinessUser));
        var gestor = await f.LoginAsync("gestor@rbac-self.test", tenant: "rbac-self");
        var otro = await MemberAsync(gestor, "otro@rbac-self.test");
        var tenantAdmin = await RoleIdAsync(gestor, RoleTemplates.TenantAdmin);
        var escalate = await gestor.Client.PutAsJsonAsync($"/api/v1/admin/members/{otro.GetProperty("membershipId")}/roles", new { roleIds = new[] { tenantAdmin } });
        Assert.Equal(HttpStatusCode.Forbidden, escalate.StatusCode);
        Assert.False(await f.Portal.DbAsync(db => db.RoleAssignments.AnyAsync(x => x.TenantId == tenantId && x.MembershipId == otro.GetProperty("membershipId").GetGuid()
            && db.Roles.Any(r => r.Id == x.RoleId && r.Key == RoleTemplates.TenantAdmin))));
    }

    [Fact]
    public async Task Rol_en_uso_no_se_elimina_y_uno_libre_si()
    {
        var (admin, tenantId) = await TenantWithAdminAsync("rbac-delete");
        var inUse = await RoleIdAsync(admin, RoleTemplates.TenantAdmin);
        var conflict = await admin.Client.DeleteAsync($"/api/v1/admin/roles/{inUse}");
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var free = await RoleIdAsync(admin, RoleTemplates.Operator);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.DeleteAsync($"/api/v1/admin/roles/{free}")).StatusCode);
        Assert.False(await f.Portal.DbAsync(db => db.Roles.AnyAsync(x => x.TenantId == tenantId && x.Key == RoleTemplates.Operator)));
        Assert.True(await f.Portal.DbAsync(db => db.AuditEvents.AnyAsync(x => x.TenantId == tenantId && x.Action == AuditActions.RoleChanged && x.ResourceId == RoleTemplates.Operator)));
    }

    [Fact]
    public async Task Grupo_otorga_roles_a_sus_integrantes_y_al_eliminarlo_se_pierden()
    {
        var (admin, _) = await TenantWithAdminAsync("rbac-group");
        var user = await f.CreateUserAsync("marta@rbac-group.test", ("rbac-group", RoleTemplates.BusinessUser));
        var marta = await MemberAsync(admin, "marta@rbac-group.test");
        var create = await admin.Client.PostAsJsonAsync("/api/v1/admin/groups", new { key = "ventas", name = "Ventas", externalGroupId = (string?)null, membershipIds = new[] { marta.GetProperty("membershipId").GetGuid() } });
        Assert.True(create.IsSuccessStatusCode, await create.Content.ReadAsStringAsync());
        var groupId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var designer = await RoleIdAsync(admin, RoleTemplates.Designer);
        var assign = await admin.Client.PostAsJsonAsync("/api/v1/admin/assignments", new { groupId, roleId = designer, scopeType = "Tenant" });
        Assert.True(assign.IsSuccessStatusCode, await assign.Content.ReadAsStringAsync());

        var group = (await admin.GetJsonAsync("/api/v1/admin/groups")).EnumerateArray().Single();
        Assert.Equal(RoleTemplates.Designer, group.GetProperty("assignments")[0].GetProperty("roleKey").GetString());
        var check = await admin.GetJsonAsync($"/api/v1/admin/access/{user.Id}?permission={Permissions.BiDesign}");
        Assert.True(check.GetProperty("check").GetProperty("allowed").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.DeleteAsync($"/api/v1/admin/groups/{groupId}")).StatusCode);
        check = await admin.GetJsonAsync($"/api/v1/admin/access/{user.Id}?permission={Permissions.BiDesign}");
        Assert.False(check.GetProperty("check").GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task Retirar_usuario_exige_reautenticacion_y_le_quita_el_acceso()
    {
        var (admin, tenantId) = await TenantWithAdminAsync("rbac-remove");
        var user = await f.CreateUserAsync("pablo@rbac-remove.test", ("rbac-remove", RoleTemplates.BusinessUser));
        var pablo = await MemberAsync(admin, "pablo@rbac-remove.test");
        var url = $"/api/v1/admin/members/{pablo.GetProperty("membershipId")}";
        var self = await MemberAsync(admin, "admin@rbac-remove.test");

        f.Portal.Time.Advance(TimeSpan.FromMinutes(6));
        var stale = await admin.Client.DeleteAsync(url);
        Assert.Equal(428, (int)stale.StatusCode);
        await admin.ReauthenticateAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.DeleteAsync($"/api/v1/admin/members/{self.GetProperty("membershipId")}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.DeleteAsync(url)).StatusCode);

        Assert.False(await f.Portal.DbAsync(db => db.Memberships.AnyAsync(x => x.TenantId == tenantId && x.UserId == user.Id)));
        Assert.False(await f.Portal.DbAsync(db => db.RoleAssignments.AnyAsync(x => x.TenantId == tenantId && x.MembershipId == pablo.GetProperty("membershipId").GetGuid())));
        Assert.True(await f.Portal.DbAsync(db => db.Users.AnyAsync(x => x.Id == user.Id)));
    }

    [Fact]
    public async Task Editar_nombre_y_reenviar_invitacion()
    {
        var (admin, _) = await TenantWithAdminAsync("rbac-edit");
        var invite = await admin.Client.PostAsJsonAsync("/api/v1/admin/members/invitations", new { email = "nuevo@rbac-edit.test", displayName = "Nuevo", roleKeys = new[] { RoleTemplates.BusinessUser, RoleTemplates.Designer } });
        Assert.True(invite.IsSuccessStatusCode, await invite.Content.ReadAsStringAsync());
        var nuevo = await MemberAsync(admin, "nuevo@rbac-edit.test");
        Assert.Equal("Invited", nuevo.GetProperty("status").GetString());
        Assert.Equal(2, nuevo.GetProperty("assignments").GetArrayLength());
        var id = nuevo.GetProperty("membershipId").GetGuid();

        var first = f.Portal.Emails.LastLinkToken("nuevo@rbac-edit.test", "invitacion#token=");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.PostAsync($"/api/v1/admin/members/{id}/invitation", null)).StatusCode);
        var second = f.Portal.Emails.LastLinkToken("nuevo@rbac-edit.test", "invitacion#token=");
        Assert.NotEqual(first, second);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{id}", new { displayName = "Nuevo Apellido" })).StatusCode);
        Assert.Equal("Nuevo Apellido", (await MemberAsync(admin, "nuevo@rbac-edit.test")).GetProperty("displayName").GetString());

        // El primer enlace quedó invalidado; el nuevo funciona y después ya no se puede reenviar.
        var (client, _) = f.NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        Assert.False((await client.PostAsJsonAsync("/api/v1/auth/invitations/accept", new { token = first, password = PortalFixture.Password })).IsSuccessStatusCode);
        await f.AcceptInvitationAsync(second);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/v1/admin/members/{id}/invitation", null)).StatusCode);
    }

    [Fact]
    public async Task No_se_renombra_a_una_persona_que_pertenece_a_otras_organizaciones()
    {
        var (admin, _) = await TenantWithAdminAsync("rbac-shared");
        await f.CreateTenantAsync("rbac-shared-2", "studio-bi");
        await f.CreateUserAsync("compartida@rbac.test", ("rbac-shared", RoleTemplates.BusinessUser), ("rbac-shared-2", RoleTemplates.BusinessUser));
        var member = await MemberAsync(admin, "compartida@rbac.test");
        var response = await admin.Client.PutAsJsonAsync($"/api/v1/admin/members/{member.GetProperty("membershipId")}", new { displayName = "Otro nombre" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
