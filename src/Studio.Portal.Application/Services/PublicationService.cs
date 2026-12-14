using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

/// <summary>Contrato público de registro (versión 1). Coincide con el ejemplo del prompt maestro.</summary>
public sealed record PublicationRegistration(
    string TenantKey, string Environment, string ApplicationKey, string ProductKey, string ResourceKey,
    string Version, string Title, string DestinationKey, string RelativePath, string RequiredPermission);

public sealed record PublicationDto(Guid Id, string TenantKey, string Environment, string ApplicationKey, string ProductKey, string ResourceKey,
    string Status, string? CurrentVersion, string? Title, string? DestinationKey, string? RelativePath, string? RequiredPermission,
    IReadOnlyList<string> Versions, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt);

public sealed record RegistrationResult(PublicationDto Publication, bool Created);

/// <summary>Cliente de servicio autenticado (client_credentials) que publica en nombre de un producto.</summary>
public sealed record ServiceCaller(string ClientId, string ProductKey);

/// <summary>
/// Publicaciones: registro idempotente, retiro y reversión. Un producto solo publica en su nombre,
/// en tenants donde está habilitado, con destinos registrados para su producto y ambiente.
/// </summary>
public sealed class PublicationService(IPortalDb db, IAuditLog audit, TimeProvider time)
{
    public async Task<RegistrationResult> RegisterAsync(ServiceCaller caller, PublicationRegistration input, CancellationToken cancellationToken)
    {
        var errors = Validate(input);
        if (errors.Count > 0) throw AppException.Validation("La publicación no es válida.", [.. errors]);
        var tenantId = await AuthorizeAsync(caller, input.TenantKey, input.ProductKey, cancellationToken);

        if (!await db.TenantEnvironments.AnyAsync(x => x.TenantId == tenantId && x.Key == input.Environment, cancellationToken))
            throw AppException.Validation("El ambiente no existe en el tenant.");
        var application = await db.Applications.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Key == input.ApplicationKey && x.IsActive, cancellationToken)
            ?? throw AppException.Validation("La aplicación de negocio no existe en el tenant.");
        var destination = await db.ProductDestinations.AsNoTracking().SingleOrDefaultAsync(x => x.Key == input.DestinationKey, cancellationToken);
        if (destination is null || destination.ProductKey != input.ProductKey || destination.EnvironmentKey != input.Environment)
            throw AppException.Validation("El destino no está registrado para este producto y ambiente.");
        var permission = Permissions.All.SingleOrDefault(x => x.Code == input.RequiredPermission);
        if (permission is null || permission.ProductKey != input.ProductKey)
            throw AppException.Validation("El permiso requerido no pertenece al producto.");

        var now = time.GetUtcNow();
        var publication = await db.Publications.Include(x => x.Versions)
            .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.EnvironmentKey == input.Environment && x.ProductKey == input.ProductKey && x.ResourceKey == input.ResourceKey, cancellationToken);
        var created = false;
        if (publication is null)
        {
            publication = new Publication { TenantId = tenantId, EnvironmentKey = input.Environment, ApplicationId = application.Id, ProductKey = input.ProductKey, ResourceKey = input.ResourceKey, CreatedAt = now };
            db.Publications.Add(publication);
            created = true;
        }

        var existing = publication.Versions.SingleOrDefault(x => x.Version == input.Version);
        if (existing is not null)
        {
            var same = existing.Title == input.Title.Trim() && existing.DestinationKey == input.DestinationKey && existing.RelativePath == input.RelativePath
                       && existing.RequiredPermission == input.RequiredPermission && publication.ApplicationId == application.Id;
            if (!same) throw AppException.Conflict("VERSION_CONFLICT", "La versión ya está registrada con otro contenido. Publica una versión nueva.");
            // Idempotente: registrar dos veces la misma versión no crea entradas nuevas.
            if (publication.Status == PublicationStatus.Active && publication.CurrentVersionId == existing.Id)
                return new RegistrationResult(await ToDtoAsync(publication.Id, cancellationToken), false);
        }
        else
        {
            existing = new PublicationVersion
            {
                PublicationId = publication.Id, TenantId = tenantId, Version = input.Version, Title = input.Title.Trim(), DestinationKey = input.DestinationKey,
                RelativePath = input.RelativePath, RequiredPermission = input.RequiredPermission, RegisteredAt = now, RegisteredBy = caller.ClientId
            };
            publication.Versions.Add(existing);
            db.PublicationVersions.Add(existing);
        }

        publication.ApplicationId = application.Id;
        publication.CurrentVersionId = existing.Id;
        publication.Status = PublicationStatus.Active;
        publication.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.PublicationRegistered, AuditOutcome.Success, tenantId, null, caller.ClientId, ActorType.Service,
            "publication", $"{input.ProductKey}:{input.ResourceKey}", new Dictionary<string, object?> { ["version"] = input.Version, ["environment"] = input.Environment }), cancellationToken);
        return new RegistrationResult(await ToDtoAsync(publication.Id, cancellationToken), created);
    }

    public async Task<PublicationDto> RetireAsync(ServiceCaller caller, string tenantKey, string environment, string productKey, string resourceKey, CancellationToken cancellationToken)
    {
        var tenantId = await AuthorizeAsync(caller, tenantKey, productKey, cancellationToken);
        var publication = await FindAsync(tenantId, environment, productKey, resourceKey, cancellationToken);
        return await RetireCoreAsync(publication, null, caller.ClientId, cancellationToken);
    }

    public async Task<PublicationDto> RollbackAsync(ServiceCaller caller, string tenantKey, string environment, string productKey, string resourceKey, string version, CancellationToken cancellationToken)
    {
        var tenantId = await AuthorizeAsync(caller, tenantKey, productKey, cancellationToken);
        var publication = await FindAsync(tenantId, environment, productKey, resourceKey, cancellationToken);
        return await RollbackCoreAsync(publication, version, null, caller.ClientId, cancellationToken);
    }

    public async Task<PublicationDto> GetAsync(ServiceCaller caller, string tenantKey, string environment, string productKey, string resourceKey, CancellationToken cancellationToken)
    {
        var tenantId = await AuthorizeAsync(caller, tenantKey, productKey, cancellationToken);
        var publication = await FindAsync(tenantId, environment, productKey, resourceKey, cancellationToken);
        return await ToDtoAsync(publication.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<PublicationDto>> ListForProductAsync(ServiceCaller caller, string tenantKey, CancellationToken cancellationToken)
    {
        var tenantId = await AuthorizeAsync(caller, tenantKey, caller.ProductKey, cancellationToken);
        var ids = await db.Publications.AsNoTracking().Where(x => x.TenantId == tenantId && x.ProductKey == caller.ProductKey).Select(x => x.Id).ToListAsync(cancellationToken);
        var result = new List<PublicationDto>();
        foreach (var id in ids) result.Add(await ToDtoAsync(id, cancellationToken));
        return result;
    }

    // Operaciones del administrador del tenant (desde el portal).

    public async Task<IReadOnlyList<PublicationDto>> ListForTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var ids = await db.Publications.AsNoTracking().Where(x => x.TenantId == tenantId).OrderBy(x => x.ProductKey).ThenBy(x => x.ResourceKey).Select(x => x.Id).ToListAsync(cancellationToken);
        var result = new List<PublicationDto>();
        foreach (var id in ids) result.Add(await ToDtoAsync(id, cancellationToken));
        return result;
    }

    public async Task<PublicationDto> RetireByAdminAsync(Actor actor, Guid publicationId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        var publication = await db.Publications.SingleOrDefaultAsync(x => x.Id == publicationId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        return await RetireCoreAsync(publication, actor.UserId, actor.Label, cancellationToken);
    }

    public async Task<PublicationDto> RollbackByAdminAsync(Actor actor, Guid publicationId, string version, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        var publication = await db.Publications.SingleOrDefaultAsync(x => x.Id == publicationId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        return await RollbackCoreAsync(publication, version, actor.UserId, actor.Label, cancellationToken);
    }

    private async Task<PublicationDto> RetireCoreAsync(Publication publication, Guid? userId, string label, CancellationToken cancellationToken)
    {
        publication.Status = PublicationStatus.Retired;
        publication.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.PublicationRetired, AuditOutcome.Success, publication.TenantId, userId, label, userId is null ? ActorType.Service : ActorType.User,
            "publication", $"{publication.ProductKey}:{publication.ResourceKey}"), cancellationToken);
        return await ToDtoAsync(publication.Id, cancellationToken);
    }

    /// <summary>La reversión solo cambia la versión referenciada; los datos del producto no se tocan.</summary>
    private async Task<PublicationDto> RollbackCoreAsync(Publication publication, string version, Guid? userId, string label, CancellationToken cancellationToken)
    {
        var target = await db.PublicationVersions.SingleOrDefaultAsync(x => x.PublicationId == publication.Id && x.Version == version, cancellationToken)
            ?? throw AppException.NotFound("La versión no existe.");
        var previous = publication.CurrentVersionId;
        publication.CurrentVersionId = target.Id;
        publication.Status = PublicationStatus.Active;
        publication.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.PublicationRolledBack, AuditOutcome.Success, publication.TenantId, userId, label, userId is null ? ActorType.Service : ActorType.User,
            "publication", $"{publication.ProductKey}:{publication.ResourceKey}", new Dictionary<string, object?> { ["version"] = version, ["previousVersionId"] = previous }), cancellationToken);
        return await ToDtoAsync(publication.Id, cancellationToken);
    }

    private async Task<Guid> AuthorizeAsync(ServiceCaller caller, string tenantKey, string productKey, CancellationToken cancellationToken)
    {
        if (!string.Equals(caller.ProductKey, productKey, StringComparison.Ordinal))
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, null, null, caller.ClientId, ActorType.Service, "publication", productKey,
                new Dictionary<string, object?> { ["reason"] = "Producto distinto al del cliente" }), cancellationToken);
            throw AppException.Forbidden("Un producto no puede publicar en nombre de otro.");
        }
        var key = Tenant.NormalizeKey(tenantKey ?? "");
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
        var enabled = tenant is not null && tenant.Status == TenantStatus.Active
                      && await db.TenantProducts.AnyAsync(x => x.TenantId == tenant.Id && x.ProductKey == productKey && x.Enabled, cancellationToken);
        if (!enabled)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, tenant?.Id, null, caller.ClientId, ActorType.Service, "publication", productKey,
                new Dictionary<string, object?> { ["reason"] = "Tenant inactivo o producto no habilitado" }), cancellationToken);
            throw AppException.Forbidden("El producto no está habilitado en ese tenant.");
        }
        return tenant!.Id;
    }

    private async Task<Publication> FindAsync(Guid tenantId, string environment, string productKey, string resourceKey, CancellationToken cancellationToken) =>
        await db.Publications.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.EnvironmentKey == environment && x.ProductKey == productKey && x.ResourceKey == resourceKey, cancellationToken)
        ?? throw AppException.NotFound("La publicación no existe.");

    private static List<string> Validate(PublicationRegistration input)
    {
        var errors = new List<string>();
        static bool Key(string? v) => v is { Length: >= 1 and <= 100 } && v.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
        if (!Key(input.TenantKey)) errors.Add("tenantKey no es válido.");
        if (!Key(input.Environment)) errors.Add("environment no es válido.");
        if (!Key(input.ApplicationKey)) errors.Add("applicationKey no es válido.");
        if (!Key(input.ProductKey)) errors.Add("productKey no es válido.");
        if (!Key(input.ResourceKey)) errors.Add("resourceKey no es válido.");
        if (!Key(input.Version) || input.Version.Length > 40) errors.Add("version no es válida.");
        if (!Key(input.DestinationKey)) errors.Add("destinationKey no es válido.");
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 160) errors.Add("title es obligatorio (máximo 160).");
        if (string.IsNullOrEmpty(input.RelativePath) || !RelativePaths.IsSafe(input.RelativePath)) errors.Add("relativePath debe ser una ruta relativa segura que empiece por '/'.");
        if (string.IsNullOrWhiteSpace(input.RequiredPermission)) errors.Add("requiredPermission es obligatorio.");
        return errors;
    }

    private async Task<PublicationDto> ToDtoAsync(Guid id, CancellationToken cancellationToken)
    {
        var p = await db.Publications.AsNoTracking().Include(x => x.Versions).Include(x => x.Application).SingleAsync(x => x.Id == id, cancellationToken);
        var tenantKey = await db.Tenants.AsNoTracking().Where(x => x.Id == p.TenantId).Select(x => x.Key).SingleAsync(cancellationToken);
        var current = p.Versions.SingleOrDefault(x => x.Id == p.CurrentVersionId);
        return new PublicationDto(p.Id, tenantKey, p.EnvironmentKey, p.Application!.Key, p.ProductKey, p.ResourceKey, p.Status.ToString(), current?.Version, current?.Title,
            current?.DestinationKey, current?.RelativePath, current?.RequiredPermission, p.Versions.OrderBy(x => x.RegisteredAt).Select(x => x.Version).ToList(), p.CreatedAt, p.UpdatedAt);
    }
}
