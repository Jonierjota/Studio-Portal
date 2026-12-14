using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record ProductDto(string Key, string Name, string? Description, string Icon, string SecurityStatus, bool IsActive, bool EnabledForTenant,
    IReadOnlyList<DestinationDto> Destinations, IReadOnlyList<ToolDto> Tools);

public sealed record DestinationDto(Guid Id, string Key, string ProductKey, string EnvironmentKey, string BaseUrl, string HealthPath, DateTimeOffset? LastCheckAt, string? LastCheckStatus);

public sealed record DestinationInput(string Key, string ProductKey, string EnvironmentKey, string BaseUrl, string? HealthPath);

public sealed record ToolDto(Guid Id, string ProductKey, string Key, string Name, string RequiredPermission, string DestinationKey, string RelativePath);

public sealed record ApplicationDto(Guid Id, string Key, string Name, string? Description, string Category, string Icon, int SortOrder, bool IsActive, int Publications);

public sealed record ApplicationInput(string Key, string Name, string? Description, string? Category, string? Icon, int SortOrder, bool IsActive);

/// <summary>Resultado de probar un destino. Solo se prueban destinos registrados (sin URL libre: evita SSRF).</summary>
public sealed record ProbeResult(bool Reachable, int? StatusCode, string Message, long ElapsedMs);

public interface IDestinationProbe
{
    Task<ProbeResult> ProbeAsync(Uri url, CancellationToken cancellationToken);
}

/// <summary>Catálogo dinámico: productos, destinos y herramientas (plataforma) y aplicaciones de negocio (tenant).</summary>
public sealed class CatalogService(IPortalDb db, AccessService access, IAuditLog audit, IDestinationProbe probe,
    Microsoft.Extensions.Options.IOptions<PortalOptions> options, TimeProvider time)
{
    public async Task<IReadOnlyList<ProductDto>> ProductsAsync(Actor actor, CancellationToken cancellationToken)
    {
        var platform = (await access.PlatformPermissionsAsync(actor.UserId, cancellationToken)).Contains(Permissions.PlatformCatalogManage);
        var tenantCatalog = actor.TenantId is { } t && await access.HasAsync(actor.UserId, t, Permissions.CatalogManage, cancellationToken);
        if (!platform && !tenantCatalog) await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformCatalogManage, audit, cancellationToken);
        var enabled = actor.TenantId is { } tenantId
            ? await db.TenantProducts.AsNoTracking().Where(x => x.TenantId == tenantId && x.Enabled).Select(x => x.ProductKey).ToListAsync(cancellationToken)
            : [];
        var products = await db.Products.AsNoTracking().OrderBy(x => x.SortOrder).ToListAsync(cancellationToken);
        var destinations = await db.ProductDestinations.AsNoTracking().OrderBy(x => x.EnvironmentKey).ToListAsync(cancellationToken);
        var tools = await db.ProductTools.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
        return products.Select(p => new ProductDto(p.Key, p.Name, p.Description, p.Icon, p.SecurityStatus.ToString(), p.IsActive, enabled.Contains(p.Key),
            destinations.Where(d => d.ProductKey == p.Key).Select(ToDto).ToList(),
            tools.Where(t => t.ProductKey == p.Key).Select(t => new ToolDto(t.Id, t.ProductKey, t.Key, t.Name, t.RequiredPermission, t.DestinationKey, t.RelativePath)).ToList())).ToList();
    }

    public async Task SetProductSecurityAsync(Actor actor, string productKey, ProductSecurityStatus status, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformCatalogManage, audit, cancellationToken);
        var product = await db.Products.SingleOrDefaultAsync(x => x.Key == productKey, cancellationToken) ?? throw AppException.NotFound();
        product.SecurityStatus = status;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.CatalogChanged, AuditOutcome.Success, null, actor.UserId, actor.Label, ResourceType: "product", ResourceId: productKey,
            Details: new Dictionary<string, object?> { ["securityStatus"] = status.ToString() }), cancellationToken);
    }

    public async Task<DestinationDto> SaveDestinationAsync(Actor actor, DestinationInput input, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformCatalogManage, audit, cancellationToken);
        var url = ValidateOrigin(input.BaseUrl);
        if (!await db.Products.AnyAsync(x => x.Key == input.ProductKey, cancellationToken)) throw AppException.Validation("El producto no existe.");
        var health = string.IsNullOrWhiteSpace(input.HealthPath) ? "/health" : input.HealthPath.Trim();
        if (!RelativePaths.IsSafe(health)) throw AppException.Validation("La ruta de salud no es válida.");
        var destination = await db.ProductDestinations.SingleOrDefaultAsync(x => x.Key == input.Key, cancellationToken);
        if (destination is null)
        {
            destination = new ProductDestination { Key = input.Key.Trim(), ProductKey = input.ProductKey, EnvironmentKey = input.EnvironmentKey.Trim(), BaseUrl = url };
            db.ProductDestinations.Add(destination);
        }
        else if (destination.ProductKey != input.ProductKey) throw AppException.Conflict("DESTINATION_PRODUCT", "El destino pertenece a otro producto.");
        destination.BaseUrl = url;
        destination.EnvironmentKey = input.EnvironmentKey.Trim();
        destination.HealthPath = health;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.CatalogChanged, AuditOutcome.Success, null, actor.UserId, actor.Label, ResourceType: "destination", ResourceId: destination.Key,
            Details: new Dictionary<string, object?> { ["baseUrl"] = url }), cancellationToken);
        return ToDto(destination);
    }

    public async Task<ProbeResult> TestDestinationAsync(Actor actor, string destinationKey, CancellationToken cancellationToken)
    {
        var platform = (await access.PlatformPermissionsAsync(actor.UserId, cancellationToken)).Contains(Permissions.PlatformCatalogManage);
        if (!platform)
        {
            var tenantId = actor.RequireTenant();
            await access.EnsureAsync(actor.UserId, tenantId, Permissions.CatalogManage, audit, cancellationToken);
        }
        var destination = await db.ProductDestinations.SingleOrDefaultAsync(x => x.Key == destinationKey, cancellationToken) ?? throw AppException.NotFound();
        var result = await probe.ProbeAsync(RelativePaths.Combine(destination.BaseUrl, destination.HealthPath), cancellationToken);
        destination.LastCheckAt = time.GetUtcNow();
        destination.LastCheckStatus = result.Reachable ? $"OK {result.StatusCode}" : result.Message;
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }

    public async Task<ToolDto> SaveToolAsync(Actor actor, ToolDto input, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformCatalogManage, audit, cancellationToken);
        var permission = Permissions.All.SingleOrDefault(x => x.Code == input.RequiredPermission);
        if (permission is null || permission.ProductKey != input.ProductKey) throw AppException.Validation("El permiso debe pertenecer al producto.");
        if (!RelativePaths.IsSafe(input.RelativePath)) throw AppException.Validation("La ruta no es válida.");
        var destination = await db.ProductDestinations.AsNoTracking().SingleOrDefaultAsync(x => x.Key == input.DestinationKey, cancellationToken);
        if (destination is null || destination.ProductKey != input.ProductKey) throw AppException.Validation("El destino no pertenece al producto.");
        var tool = await db.ProductTools.SingleOrDefaultAsync(x => x.ProductKey == input.ProductKey && x.Key == input.Key, cancellationToken);
        if (tool is null)
        {
            tool = new ProductTool { ProductKey = input.ProductKey, Key = input.Key, Name = input.Name, RequiredPermission = input.RequiredPermission, DestinationKey = input.DestinationKey };
            db.ProductTools.Add(tool);
        }
        tool.Name = input.Name.Trim();
        tool.RequiredPermission = input.RequiredPermission;
        tool.DestinationKey = input.DestinationKey;
        tool.RelativePath = input.RelativePath;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.CatalogChanged, AuditOutcome.Success, null, actor.UserId, actor.Label, ResourceType: "tool", ResourceId: $"{tool.ProductKey}:{tool.Key}"), cancellationToken);
        return new ToolDto(tool.Id, tool.ProductKey, tool.Key, tool.Name, tool.RequiredPermission, tool.DestinationKey, tool.RelativePath);
    }

    // ---------- Aplicaciones de negocio del tenant ----------

    public async Task<IReadOnlyList<ApplicationDto>> ApplicationsAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.CatalogManage, audit, cancellationToken);
        var counts = await db.Publications.AsNoTracking().Where(x => x.TenantId == tenantId).GroupBy(x => x.ApplicationId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var apps = await db.Applications.AsNoTracking().Where(x => x.TenantId == tenantId).OrderBy(x => x.Category).ThenBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(cancellationToken);
        return apps.Select(a => new ApplicationDto(a.Id, a.Key, a.Name, a.Description, a.Category, a.Icon, a.SortOrder, a.IsActive, counts.FirstOrDefault(c => c.Key == a.Id)?.Count ?? 0)).ToList();
    }

    public async Task<ApplicationDto> SaveApplicationAsync(Actor actor, Guid? id, ApplicationInput input, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.CatalogManage, audit, cancellationToken);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 120) throw AppException.Validation("El nombre es obligatorio (máximo 120).");
        BusinessApplication app;
        if (id is null)
        {
            var key = Tenant.NormalizeKey(input.Key ?? "");
            if (!Tenant.IsValidKey(key)) throw AppException.Validation("La clave debe tener de 3 a 40 letras minúsculas, números o guiones.");
            if (await db.Applications.AnyAsync(x => x.TenantId == tenantId && x.Key == key, cancellationToken)) throw AppException.Conflict("APP_KEY_TAKEN", "Ya existe una aplicación con esa clave.");
            app = new BusinessApplication { TenantId = tenantId, Key = key, Name = input.Name.Trim() };
            db.Applications.Add(app);
        }
        else app = await db.Applications.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        app.Name = input.Name.Trim();
        app.Description = input.Description?.Trim();
        app.Category = string.IsNullOrWhiteSpace(input.Category) ? "General" : input.Category.Trim();
        app.Icon = string.IsNullOrWhiteSpace(input.Icon) ? "▣" : input.Icon.Trim()[..Math.Min(4, input.Icon.Trim().Length)];
        app.SortOrder = input.SortOrder;
        app.IsActive = input.IsActive;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.CatalogChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "application", ResourceId: app.Key), cancellationToken);
        return (await ApplicationsAsync(actor, cancellationToken)).Single(x => x.Id == app.Id);
    }

    private string ValidateOrigin(string value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
            throw AppException.Validation("El destino debe ser una URL absoluta sin consulta, fragmento ni credenciales.");
        var localDev = options.Value.AllowInsecureLocalDestinations && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        if (uri.Scheme != Uri.UriSchemeHttps && !localDev) throw AppException.Validation("El destino debe usar HTTPS.");
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private static DestinationDto ToDto(ProductDestination d) => new(d.Id, d.Key, d.ProductKey, d.EnvironmentKey, d.BaseUrl, d.HealthPath, d.LastCheckAt, d.LastCheckStatus);
}
