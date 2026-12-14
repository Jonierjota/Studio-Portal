using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record AppCardDto(Guid PublicationId, string Title, string ApplicationKey, string ApplicationName, string Category, string Icon,
    string ProductKey, string ProductName, string ResourceKey, string Version, bool Favorite, DateTimeOffset? LastOpenedAt);

public sealed record ToolCardDto(Guid Id, string ProductKey, string ProductName, string Name, string Icon, string Url);

public sealed record LaunchDto(string Url);

/// <summary>Inicio del usuario: aplicaciones autorizadas, herramientas, favoritos y recientes del tenant activo.</summary>
public sealed class HomeService(IPortalDb db, AccessService access, IAuditLog audit, Microsoft.Extensions.Options.IOptions<HomeOptions> options, TimeProvider time)
{
    public async Task<IReadOnlyList<AppCardDto>> MyApplicationsAsync(Actor actor, string? search, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        var environment = options.Value.Environment;
        var rows = await (
            from p in db.Publications.AsNoTracking()
            join v in db.PublicationVersions.AsNoTracking() on p.CurrentVersionId equals v.Id
            join a in db.Applications.AsNoTracking() on p.ApplicationId equals a.Id
            join product in db.Products.AsNoTracking() on p.ProductKey equals product.Key
            join tp in db.TenantProducts.AsNoTracking() on new { p.TenantId, p.ProductKey } equals new { tp.TenantId, tp.ProductKey }
            where p.TenantId == tenantId && p.EnvironmentKey == environment && p.Status == PublicationStatus.Active && a.IsActive && tp.Enabled
                  && product.IsActive && product.SecurityStatus == ProductSecurityStatus.Verified
            select new { p.Id, v.Title, v.Version, v.RequiredPermission, AppKey = a.Key, AppName = a.Name, a.Category, a.Icon, a.SortOrder, p.ProductKey, ProductName = product.Name, p.ResourceKey })
            .ToListAsync(cancellationToken);
        var favorites = await db.Favorites.AsNoTracking().Where(x => x.TenantId == tenantId && x.UserId == actor.UserId).Select(x => x.PublicationId).ToListAsync(cancellationToken);
        var recents = await db.Recents.AsNoTracking().Where(x => x.TenantId == tenantId && x.UserId == actor.UserId).ToDictionaryAsync(x => x.PublicationId, x => x.LastOpenedAt, cancellationToken);

        var result = new List<AppCardDto>();
        foreach (var row in rows.OrderBy(r => r.Category).ThenBy(r => r.SortOrder).ThenBy(r => r.Title))
        {
            var scope = new AccessScope(environment, row.AppKey, null, $"{row.ProductKey}:{row.ResourceKey}");
            if (!(await access.CheckAsync(actor.UserId, tenantId, row.RequiredPermission, scope, cancellationToken)).Allowed) continue;
            if (!string.IsNullOrWhiteSpace(search) && !(row.Title + " " + row.AppName + " " + row.ProductName).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(new AppCardDto(row.Id, row.Title, row.AppKey, row.AppName, row.Category, row.Icon, row.ProductKey, row.ProductName, row.ResourceKey, row.Version,
                favorites.Contains(row.Id), recents.TryGetValue(row.Id, out var last) ? last : null));
        }
        return result;
    }

    /// <summary>Resuelve la URL en el servidor a partir del destino registrado, revalidando el permiso.</summary>
    public async Task<LaunchDto> LaunchAsync(Actor actor, Guid publicationId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        var row = await (
            from p in db.Publications.AsNoTracking()
            join v in db.PublicationVersions.AsNoTracking() on p.CurrentVersionId equals v.Id
            join a in db.Applications.AsNoTracking() on p.ApplicationId equals a.Id
            join d in db.ProductDestinations.AsNoTracking() on v.DestinationKey equals d.Key
            join product in db.Products.AsNoTracking() on p.ProductKey equals product.Key
            where p.Id == publicationId && p.TenantId == tenantId
            select new { p, v, AppKey = a.Key, AppActive = a.IsActive, d.BaseUrl, d.ProductKey, product.SecurityStatus, ProductActive = product.IsActive })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null || row.p.Status != PublicationStatus.Active || !row.AppActive || row.ProductKey != row.p.ProductKey || !row.ProductActive)
            throw AppException.NotFound("La aplicación no está disponible.");
        if (row.SecurityStatus != ProductSecurityStatus.Verified)
            throw new AppException(409, "PRODUCT_SECURITY_PENDING", "El producto aún no tiene la seguridad integrada; su acceso está restringido.");
        var scope = new AccessScope(row.p.EnvironmentKey, row.AppKey, null, $"{row.p.ProductKey}:{row.p.ResourceKey}");
        await access.EnsureAsync(actor.UserId, tenantId, row.v.RequiredPermission, audit, cancellationToken, scope);

        var now = time.GetUtcNow();
        var recent = await db.Recents.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.UserId == actor.UserId && x.PublicationId == publicationId, cancellationToken);
        if (recent is null) db.Recents.Add(new UserRecent { TenantId = tenantId, UserId = actor.UserId, PublicationId = publicationId, LastOpenedAt = now });
        else recent.LastOpenedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return new LaunchDto(RelativePaths.Combine(row.BaseUrl, row.v.RelativePath).ToString());
    }

    public async Task SetFavoriteAsync(Actor actor, Guid publicationId, bool favorite, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        if (!await db.Publications.AnyAsync(x => x.Id == publicationId && x.TenantId == tenantId, cancellationToken)) throw AppException.NotFound();
        var existing = await db.Favorites.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.UserId == actor.UserId && x.PublicationId == publicationId, cancellationToken);
        if (favorite && existing is null) db.Favorites.Add(new UserFavorite { TenantId = tenantId, UserId = actor.UserId, PublicationId = publicationId, CreatedAt = time.GetUtcNow() });
        if (!favorite && existing is not null) db.Favorites.Remove(existing);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ToolCardDto>> ToolsAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        var environment = options.Value.Environment;
        var tools = await (
            from t in db.ProductTools.AsNoTracking()
            join p in db.Products.AsNoTracking() on t.ProductKey equals p.Key
            join d in db.ProductDestinations.AsNoTracking() on t.DestinationKey equals d.Key
            join tp in db.TenantProducts.AsNoTracking() on t.ProductKey equals tp.ProductKey
            where tp.TenantId == tenantId && tp.Enabled && p.IsActive && p.SecurityStatus == ProductSecurityStatus.Verified && d.EnvironmentKey == environment
            select new { t, p.Name, p.Icon, d.BaseUrl }).ToListAsync(cancellationToken);
        var permissions = await access.TenantWidePermissionsAsync(actor.UserId, tenantId, cancellationToken);
        return tools.Where(x => permissions.Contains(x.t.RequiredPermission))
            .Select(x => new ToolCardDto(x.t.Id, x.t.ProductKey, x.Name, x.t.Name, x.Icon, RelativePaths.Combine(x.BaseUrl, x.t.RelativePath).ToString())).ToList();
    }
}

public sealed class HomeOptions
{
    /// <summary>Ambiente que muestra esta instancia del portal (dev, test o prod).</summary>
    public string Environment { get; set; } = "test";
}
