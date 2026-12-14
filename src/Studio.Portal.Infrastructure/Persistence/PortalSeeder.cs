using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Security;
using static OpenIddict.Abstractions.OpenIddictConstants;
using OidcPermissions = OpenIddict.Abstractions.OpenIddictConstants.Permissions;
using DomainPermissions = Studio.Portal.Domain.Permissions;

namespace Studio.Portal.Infrastructure.Persistence;

/// <summary>Datos de referencia idempotentes: permisos, productos, política base, alcances OIDC y clientes configurados.</summary>
public sealed class PortalSeeder(PortalDbContext db, IOpenIddictApplicationManager applications, IOpenIddictScopeManager scopes,
    IOptions<OidcOptions> oidc, TimeProvider time, ILogger<PortalSeeder> logger)
{
    public static readonly IReadOnlyList<(string Key, string Name, string Icon, string Description, string Scope, string Audience)> ProductCatalog =
    [
        ("studio-forms", "Studio Forms", "▤", "Formularios y aplicaciones low-code.", "forms.api", "studio-forms-api"),
        ("studio-bi", "Studio BI", "▥", "Tableros y recursos analíticos.", "bi.api", "studio-bi-api"),
        ("studio-brm", "Studio BRM", "◇", "Reglas y decisiones de negocio.", "brm.api", "studio-brm-api"),
        ("studio-workflow", "Studio Workflow", "⇄", "Procesos y tareas.", "workflow.api", "studio-workflow-api"),
        ("studio-ia", "Studio IA", "✦", "Agentes y capacidades de IA.", "ia.api", "studio-ia-api"),
    ];

    public const string PublicationsScope = "portal.publications";

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var existingPermissions = await db.PermissionCatalog.ToDictionaryAsync(x => x.Code, cancellationToken);
        foreach (var permission in DomainPermissions.All)
        {
            if (existingPermissions.TryGetValue(permission.Code, out var row))
            {
                row.Name = permission.Name; row.ProductKey = permission.ProductKey; row.Level = permission.Level; row.IsAdministrative = permission.IsAdministrative;
            }
            else db.PermissionCatalog.Add(new Permission { Code = permission.Code, Name = permission.Name, ProductKey = permission.ProductKey, Level = permission.Level, IsAdministrative = permission.IsAdministrative });
        }

        var order = 0;
        foreach (var (key, name, icon, description, _, _) in ProductCatalog)
        {
            order += 10;
            if (!await db.Products.AnyAsync(x => x.Key == key, cancellationToken))
                db.Products.Add(new Product { Key = key, Name = name, Icon = icon, Description = description, SortOrder = order, SecurityStatus = ProductSecurityStatus.Pending });
        }

        if (!await db.PolicyVersions.AnyAsync(x => x.TenantId == null, cancellationToken))
            db.PolicyVersions.Add(new SecurityPolicyVersion { TenantId = null, Version = 1, Settings = SecurityPolicySettings.Default, CreatedAt = time.GetUtcNow(), CreatedBy = "sistema", Reason = "Política base inicial de producto" });
        await db.SaveChangesAsync(cancellationToken);

        foreach (var (_, name, _, _, scope, audience) in ProductCatalog)
            await EnsureScopeAsync(scope, $"API de {name}", audience, cancellationToken);
        await EnsureScopeAsync(PublicationsScope, "Registro de publicaciones del portal", "studio-portal-api", cancellationToken);

        foreach (var client in oidc.Value.Clients) await EnsureClientAsync(client, cancellationToken);
    }

    public async Task EnsureClientAsync(OidcClientOptions client, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(client.Secret))
        {
            logger.LogWarning("El cliente {ClientId} no tiene secreto configurado; no se registra.", client.ClientId);
            return;
        }
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientSecret = client.Secret,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = string.IsNullOrEmpty(client.DisplayName) ? client.ClientId : client.DisplayName,
        };
        if (client.Type == "service")
        {
            descriptor.Permissions.Add(OidcPermissions.Endpoints.Token);
            descriptor.Permissions.Add(OidcPermissions.GrantTypes.ClientCredentials);
        }
        else
        {
            descriptor.Permissions.UnionWith([OidcPermissions.Endpoints.Authorization, OidcPermissions.Endpoints.Token, OidcPermissions.Endpoints.EndSession, OidcPermissions.Endpoints.Revocation,
                OidcPermissions.Endpoints.Introspection, OidcPermissions.GrantTypes.AuthorizationCode, OidcPermissions.GrantTypes.RefreshToken, OidcPermissions.ResponseTypes.Code,
                OidcPermissions.Scopes.Email, OidcPermissions.Scopes.Profile]);
            descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
            foreach (var uri in client.RedirectUris) descriptor.RedirectUris.Add(new Uri(uri));
            foreach (var uri in client.PostLogoutRedirectUris) descriptor.PostLogoutRedirectUris.Add(new Uri(uri));
        }
        foreach (var scope in client.Scopes) descriptor.Permissions.Add(OidcPermissions.Prefixes.Scope + scope);

        var existing = await applications.FindByClientIdAsync(client.ClientId, cancellationToken);
        if (existing is null) await applications.CreateAsync(descriptor, cancellationToken);
        else await applications.UpdateAsync(existing, descriptor, cancellationToken);

        if (client.ProductKey is { } product)
        {
            var binding = await db.ServiceClients.SingleOrDefaultAsync(x => x.ClientId == client.ClientId, cancellationToken);
            var kind = client.Type == "service" ? ServiceClientKind.Publisher : ServiceClientKind.ResourceApplication;
            if (binding is null) db.ServiceClients.Add(new ServiceClientBinding { ClientId = client.ClientId, ProductKey = product, Kind = kind, CreatedAt = time.GetUtcNow() });
            else { binding.ProductKey = product; binding.Kind = kind; }
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task EnsureScopeAsync(string name, string display, string resource, CancellationToken cancellationToken)
    {
        if (await scopes.FindByNameAsync(name, cancellationToken) is not null) return;
        var descriptor = new OpenIddictScopeDescriptor { Name = name, DisplayName = display };
        descriptor.Resources.Add(resource);
        await scopes.CreateAsync(descriptor, cancellationToken);
    }
}
