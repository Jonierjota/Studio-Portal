using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Security;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Security;

namespace Studio.Portal.Infrastructure.Persistence;

/// <summary>
/// Datos ficticios de desarrollo: dos tenants, aplicaciones, publicaciones, invitaciones y clientes OIDC de referencia.
/// No crea contraseñas: imprime enlaces de invitación y secretos generados una sola vez.
/// </summary>
public sealed class DemoSeeder(PortalDbContext db, TenantService tenants, PortalSeeder seeder, IOptions<PortalOptions> portal, TimeProvider time)
{
    public sealed record DemoOutput(IReadOnlyList<string> Lines);

    public async Task<DemoOutput> SeedAsync(string formsOrigin, string biOrigin, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var now = time.GetUtcNow();

        // Solo en desarrollo: los productos de referencia se marcan verificados porque la app de ejemplo valida los tokens del portal.
        foreach (var (product, origin, path) in new[] { ("studio-forms", formsOrigin, "/designer"), ("studio-bi", biOrigin, "/designer") })
        {
            var p = await db.Products.SingleAsync(x => x.Key == product, cancellationToken);
            p.SecurityStatus = ProductSecurityStatus.Verified;
            var key = product.Replace("studio-", "", StringComparison.Ordinal) + "-runtime-test";
            if (!await db.ProductDestinations.AnyAsync(x => x.Key == key, cancellationToken))
                db.ProductDestinations.Add(new ProductDestination { Key = key, ProductKey = product, EnvironmentKey = "test", BaseUrl = origin, HealthPath = "/health" });
            if (!await db.ProductTools.AnyAsync(x => x.ProductKey == product && x.Key == "designer", cancellationToken))
                db.ProductTools.Add(new ProductTool { ProductKey = product, Key = "designer", Name = product == "studio-forms" ? "Diseñador de formularios" : "Diseñador de tableros",
                    RequiredPermission = product == "studio-forms" ? Permissions.FormsDesign : Permissions.BiDesign, DestinationKey = key, RelativePath = path });
        }
        await db.SaveChangesAsync(cancellationToken);

        var a = await EnsureTenantAsync("demo-a", "Organización Demo A", ["studio-forms", "studio-bi", "studio-workflow", "studio-brm", "studio-ia"], now, cancellationToken);
        var b = await EnsureTenantAsync("demo-b", "Organización Demo B", ["studio-bi", "studio-workflow"], now, cancellationToken);

        var vacaciones = await EnsureAppAsync(a, "vacaciones", "Solicitudes de vacaciones", "Talento humano", "✈", cancellationToken);
        var indicadoresA = await EnsureAppAsync(a, "indicadores", "Indicadores comerciales", "Análisis", "▥", cancellationToken);
        var indicadoresB = await EnsureAppAsync(b, "indicadores", "Indicadores comerciales", "Análisis", "▥", cancellationToken);
        await EnsurePublicationAsync(a, vacaciones, "studio-forms", "solicitud-vacaciones", "Solicitar vacaciones", "forms-runtime-test", "/forms/solicitud-vacaciones", Permissions.FormsSubmit, now, cancellationToken);
        await EnsurePublicationAsync(a, indicadoresA, "studio-bi", "tablero-ventas", "Tablero de ventas", "bi-runtime-test", "/bi/tablero-ventas", Permissions.BiView, now, cancellationToken);
        await EnsurePublicationAsync(b, indicadoresB, "studio-bi", "tablero-ventas", "Tablero de ventas", "bi-runtime-test", "/bi/tablero-ventas", Permissions.BiView, now, cancellationToken);

        var lectorB = await db.Roles.SingleOrDefaultAsync(x => x.TenantId == b && x.Key == "lector-tableros", cancellationToken);
        if (lectorB is null)
        {
            lectorB = new Role { TenantId = b, Key = "lector-tableros", Name = "Lector de tableros", Description = "Solo consulta tableros.", CreatedAt = now };
            db.Roles.Add(lectorB);
            db.RolePermissions.Add(new RolePermission { TenantId = b, RoleId = lectorB.Id, PermissionCode = Permissions.BiView });
            await db.SaveChangesAsync(cancellationToken);
        }

        lines.Add("Invitaciones (un solo uso, vencen en 7 días):");
        lines.Add(await InviteAsync(a, "admin-a@demo.local", "Administradora Demo A", RoleTemplates.TenantAdmin, now, cancellationToken));
        lines.Add(await InviteAsync(a, "ana@demo.local", "Ana Demo", RoleTemplates.BusinessUser, now, cancellationToken));
        lines.Add(await InviteAsync(b, "ana@demo.local", "Ana Demo", "lector-tableros", now, cancellationToken));
        lines.Add(await InviteAsync(a, "diego@demo.local", "Diego Diseñador", RoleTemplates.Designer, now, cancellationToken));

        lines.Add("");
        lines.Add("Clientes OIDC (secretos generados ahora; guárdelos como variables de entorno, no en el repositorio):");
        foreach (var client in new[]
                 {
                     new OidcClientOptions { ClientId = "ref-forms", DisplayName = "Referencia Forms", RedirectUris = [formsOrigin + "/signin-oidc"], PostLogoutRedirectUris = [formsOrigin + "/"], Scopes = ["forms.api", "offline_access"], ProductKey = "studio-forms" },
                     new OidcClientOptions { ClientId = "ref-bi", DisplayName = "Referencia BI", RedirectUris = [biOrigin + "/signin-oidc"], PostLogoutRedirectUris = [biOrigin + "/"], Scopes = ["bi.api", "offline_access"], ProductKey = "studio-bi" },
                     new OidcClientOptions { ClientId = "forms-publisher", DisplayName = "Publicador Studio Forms", Type = "service", Scopes = [PortalSeeder.PublicationsScope], ProductKey = "studio-forms" },
                 })
        {
            client.Secret = Tokens.New();
            await seeder.EnsureClientAsync(client, cancellationToken);
            lines.Add($"  {client.ClientId}: {client.Secret}");
        }
        return new DemoOutput(lines);
    }

    private async Task<Guid> EnsureTenantAsync(string key, string name, string[] products, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var existing = await db.Tenants.SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (existing is not null) return existing.Id;
        var tenant = new Tenant { Key = key, Name = name, CreatedAt = now };
        db.Tenants.Add(tenant);
        foreach (var env in new[] { ("dev", "Desarrollo"), ("test", "Pruebas"), ("prod", "Producción") })
            db.TenantEnvironments.Add(new TenantEnvironment { TenantId = tenant.Id, Key = env.Item1, Name = env.Item2 });
        foreach (var product in products) db.TenantProducts.Add(new TenantProduct { TenantId = tenant.Id, ProductKey = product, Enabled = true, UpdatedAt = now });
        tenants.SeedRoles(tenant.Id);
        await db.SaveChangesAsync(cancellationToken);
        return tenant.Id;
    }

    private async Task<Guid> EnsureAppAsync(Guid tenantId, string key, string name, string category, string icon, CancellationToken cancellationToken)
    {
        var app = await db.Applications.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Key == key, cancellationToken);
        if (app is not null) return app.Id;
        app = new BusinessApplication { TenantId = tenantId, Key = key, Name = name, Category = category, Icon = icon };
        db.Applications.Add(app);
        await db.SaveChangesAsync(cancellationToken);
        return app.Id;
    }

    private async Task EnsurePublicationAsync(Guid tenantId, Guid appId, string product, string resource, string title, string destination, string path, string permission, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await db.Publications.AnyAsync(x => x.TenantId == tenantId && x.ProductKey == product && x.ResourceKey == resource && x.EnvironmentKey == "test", cancellationToken)) return;
        var publication = new Publication { TenantId = tenantId, EnvironmentKey = "test", ApplicationId = appId, ProductKey = product, ResourceKey = resource, CreatedAt = now };
        var version = new PublicationVersion { PublicationId = publication.Id, TenantId = tenantId, Version = "1.0.0", Title = title, DestinationKey = destination, RelativePath = path, RequiredPermission = permission, RegisteredAt = now, RegisteredBy = "demo" };
        publication.CurrentVersionId = version.Id;
        db.Publications.Add(publication);
        db.PublicationVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<string> InviteAsync(Guid tenantId, string email, string name, string roleKey, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email, cancellationToken);
        if (user is null) { user = new PortalUser { Email = email, DisplayName = name, CreatedAt = now }; db.Users.Add(user); }
        var membership = await db.Memberships.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.UserId == user.Id, cancellationToken);
        if (membership is null) { membership = new Membership { TenantId = tenantId, UserId = user.Id, Status = MembershipStatus.Invited, CreatedAt = now }; db.Memberships.Add(membership); }
        var role = await db.Roles.SingleAsync(x => x.TenantId == tenantId && x.Key == roleKey, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (!await db.RoleAssignments.AnyAsync(x => x.MembershipId == membership.Id && x.RoleId == role.Id, cancellationToken))
            db.RoleAssignments.Add(new RoleAssignment { TenantId = tenantId, RoleId = role.Id, MembershipId = membership.Id, CreatedAt = now, CreatedBy = "demo" });
        var token = Tokens.New();
        db.OneTimeTokens.Add(new OneTimeToken { Purpose = OneTimeTokenPurpose.Invitation, TokenHash = Tokens.Hash(token), UserId = user.Id, TenantId = tenantId, Email = email, CreatedAt = now, ExpiresAt = now.AddDays(7) });
        await db.SaveChangesAsync(cancellationToken);
        var tenantKey = await db.Tenants.Where(x => x.Id == tenantId).Select(x => x.Key).SingleAsync(cancellationToken);
        return $"  {email} → {tenantKey} ({roleKey}): {portal.Value.PublicOrigin.TrimEnd('/')}/invitacion#token={token}";
    }
}
