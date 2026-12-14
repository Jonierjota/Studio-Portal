using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record TenantInput(string Key, string Name, string? Language, string? TimeZone, string? LogoUrl, string? PrimaryColor,
    string[]? Domains, string[]? Environments, string[]? Products);

public sealed record TenantDto(Guid Id, string Key, string Name, string Status, string Language, string TimeZone, string? LogoUrl, string? PrimaryColor,
    IReadOnlyList<TenantDomainDto> Domains, IReadOnlyList<string> Environments, IReadOnlyList<string> Products, string? SuspendedReason, int Members);

public sealed record TenantDomainDto(string Domain, bool Verified);

/// <summary>Administración de organizaciones (solo administradores de plataforma).</summary>
public sealed class TenantService(IPortalDb db, AccessService access, IAuditLog audit, ITokenRevoker tokens, TimeProvider time)
{
    public async Task<IReadOnlyList<TenantDto>> ListAsync(Actor actor, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        var ids = await db.Tenants.AsNoTracking().OrderBy(x => x.Name).Select(x => x.Id).ToListAsync(cancellationToken);
        var result = new List<TenantDto>();
        foreach (var id in ids) result.Add(await ToDtoAsync(id, cancellationToken));
        return result;
    }

    public async Task<TenantDto> GetAsync(Actor actor, Guid id, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        return await ToDtoAsync(id, cancellationToken);
    }

    public async Task<TenantDto> CreateAsync(Actor actor, TenantInput input, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        var key = Tenant.NormalizeKey(input.Key ?? "");
        if (!Tenant.IsValidKey(key)) throw AppException.Validation("El código debe tener de 3 a 40 letras minúsculas, números o guiones.");
        if (string.IsNullOrWhiteSpace(input.Name)) throw AppException.Validation("El nombre es obligatorio.");
        if (await db.Tenants.AnyAsync(x => x.Key == key, cancellationToken)) throw AppException.Conflict("TENANT_KEY_TAKEN", "Ya existe una organización con ese código.");
        var tenant = new Tenant { Key = key, Name = input.Name.Trim(), CreatedAt = time.GetUtcNow() };
        Apply(tenant, input);
        db.Tenants.Add(tenant);
        foreach (var env in Distinct(input.Environments, ["dev", "test", "prod"]))
            db.TenantEnvironments.Add(new TenantEnvironment { TenantId = tenant.Id, Key = env, Name = EnvironmentName(env) });
        await SyncDomainsAsync(tenant, input.Domains, cancellationToken);
        await SyncProductsAsync(tenant.Id, input.Products, cancellationToken);
        SeedRoles(tenant.Id);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.TenantCreated, AuditOutcome.Success, tenant.Id, actor.UserId, actor.Label, ResourceType: "tenant", ResourceId: key), cancellationToken);
        return await ToDtoAsync(tenant.Id, cancellationToken);
    }

    public async Task<TenantDto> UpdateAsync(Actor actor, Guid id, TenantInput input, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        var tenant = await db.Tenants.SingleOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw AppException.NotFound();
        if (!string.IsNullOrWhiteSpace(input.Name)) tenant.Name = input.Name.Trim();
        Apply(tenant, input);
        tenant.UpdatedAt = time.GetUtcNow();
        if (input.Environments is not null)
        {
            var existing = await db.TenantEnvironments.Where(x => x.TenantId == id).ToListAsync(cancellationToken);
            foreach (var env in Distinct(input.Environments, []).Where(e => existing.All(x => x.Key != e)))
                db.TenantEnvironments.Add(new TenantEnvironment { TenantId = id, Key = env, Name = EnvironmentName(env) });
        }
        await SyncDomainsAsync(tenant, input.Domains, cancellationToken);
        await SyncProductsAsync(id, input.Products, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.TenantUpdated, AuditOutcome.Success, id, actor.UserId, actor.Label, ResourceType: "tenant", ResourceId: tenant.Key), cancellationToken);
        return await ToDtoAsync(id, cancellationToken);
    }

    /// <summary>Suspender corta el acceso de inmediato: las sesiones pierden el contexto y se revocan los tokens.</summary>
    public async Task<TenantDto> SetStatusAsync(Actor actor, Guid id, bool active, string? reason, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        var tenant = await db.Tenants.SingleOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw AppException.NotFound();
        if (!active && string.IsNullOrWhiteSpace(reason)) throw AppException.Validation("Indica el motivo de la suspensión.");
        tenant.Status = active ? TenantStatus.Active : TenantStatus.Suspended;
        tenant.SuspendedReason = active ? null : reason!.Trim();
        tenant.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        if (!active)
        {
            await db.Sessions.Where(x => x.ActiveTenantId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ActiveTenantId, (Guid?)null), cancellationToken);
            var users = await db.Memberships.Where(x => x.TenantId == id).Select(x => x.UserId).ToListAsync(cancellationToken);
            foreach (var userId in users) await RevokeAppTokensAsync(userId, cancellationToken);
        }
        await audit.WriteAsync(new AuditRecord(active ? AuditActions.TenantActivated : AuditActions.TenantSuspended, AuditOutcome.Success, id, actor.UserId, actor.Label,
            ResourceType: "tenant", ResourceId: tenant.Key, Details: new Dictionary<string, object?> { ["reason"] = reason }), cancellationToken);
        return await ToDtoAsync(id, cancellationToken);
    }

    // Las sesiones del portal pierden el contexto del tenant en la siguiente petición; los tokens de aplicaciones se revocan ya.
    private Task RevokeAppTokensAsync(Guid userId, CancellationToken cancellationToken) => tokens.RevokeUserTokensAsync(userId, cancellationToken);

    public void SeedRoles(Guid tenantId)
    {
        var now = time.GetUtcNow();
        foreach (var template in RoleTemplates.All)
        {
            var role = new Role { TenantId = tenantId, Key = template.Key, Name = template.Name, Description = template.Description, CreatedFromTemplate = true, CreatedAt = now };
            db.Roles.Add(role);
            foreach (var code in template.Permissions)
                db.RolePermissions.Add(new RolePermission { TenantId = tenantId, RoleId = role.Id, PermissionCode = code });
        }
    }

    private async Task SyncDomainsAsync(Tenant tenant, string[]? domains, CancellationToken cancellationToken)
    {
        if (domains is null) return;
        var wanted = domains.Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 2 && d.Contains('.')).Distinct().ToList();
        var existing = await db.TenantDomains.Where(x => x.TenantId == tenant.Id).ToListAsync(cancellationToken);
        db.TenantDomains.RemoveRange(existing.Where(x => !wanted.Contains(x.Domain)));
        foreach (var domain in wanted.Where(d => existing.All(x => x.Domain != d)))
        {
            if (await db.TenantDomains.AnyAsync(x => x.Domain == domain && x.TenantId != tenant.Id && x.Verified, cancellationToken))
                throw AppException.Conflict("DOMAIN_TAKEN", $"El dominio {domain} ya está verificado por otra organización.");
            db.TenantDomains.Add(new TenantDomain { TenantId = tenant.Id, Domain = domain, Verified = false });
        }
    }

    /// <summary>Marca un dominio como verificado (registro DNS comprobado fuera de banda por la plataforma).</summary>
    public async Task VerifyDomainAsync(Actor actor, Guid tenantId, string domain, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        var normalized = domain.Trim().ToLowerInvariant();
        var row = await db.TenantDomains.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Domain == normalized, cancellationToken) ?? throw AppException.NotFound();
        if (await db.TenantDomains.AnyAsync(x => x.Domain == normalized && x.TenantId != tenantId && x.Verified, cancellationToken))
            throw AppException.Conflict("DOMAIN_TAKEN", "El dominio ya está verificado por otra organización.");
        row.Verified = true;
        row.VerifiedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.TenantUpdated, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "tenant-domain", ResourceId: normalized), cancellationToken);
    }

    private async Task SyncProductsAsync(Guid tenantId, string[]? products, CancellationToken cancellationToken)
    {
        if (products is null) return;
        var known = await db.Products.Select(x => x.Key).ToListAsync(cancellationToken);
        var unknown = products.Where(p => !known.Contains(p)).ToList();
        if (unknown.Count > 0) throw AppException.Validation("Productos desconocidos: " + string.Join(", ", unknown));
        var existing = await db.TenantProducts.Where(x => x.TenantId == tenantId).ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        foreach (var row in existing) { var enabled = products.Contains(row.ProductKey); if (row.Enabled != enabled) { row.Enabled = enabled; row.UpdatedAt = now; } }
        foreach (var key in products.Distinct().Where(p => existing.All(x => x.ProductKey != p)))
            db.TenantProducts.Add(new TenantProduct { TenantId = tenantId, ProductKey = key, Enabled = true, UpdatedAt = now });
    }

    private static void Apply(Tenant tenant, TenantInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Language)) tenant.Language = input.Language.Trim();
        if (!string.IsNullOrWhiteSpace(input.TimeZone))
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(input.TimeZone.Trim(), out _)) throw AppException.Validation("La zona horaria no es válida.");
            tenant.TimeZone = input.TimeZone.Trim();
        }
        if (input.LogoUrl is not null)
        {
            if (input.LogoUrl.Length > 0 && (!Uri.TryCreate(input.LogoUrl, UriKind.Absolute, out var logo) || logo.Scheme != Uri.UriSchemeHttps))
                throw AppException.Validation("El logo debe ser una URL HTTPS.");
            tenant.LogoUrl = input.LogoUrl.Length == 0 ? null : input.LogoUrl;
        }
        if (input.PrimaryColor is not null)
        {
            if (input.PrimaryColor.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(input.PrimaryColor, "^#[0-9A-Fa-f]{6}$"))
                throw AppException.Validation("El color debe tener formato #RRGGBB.");
            tenant.PrimaryColor = input.PrimaryColor.Length == 0 ? null : input.PrimaryColor;
        }
    }

    private static IEnumerable<string> Distinct(string[]? values, string[] fallback) =>
        (values is { Length: > 0 } ? values : fallback).Select(v => v.Trim().ToLowerInvariant()).Where(v => v.Length is > 0 and <= 20).Distinct();

    private static string EnvironmentName(string key) => key switch { "dev" => "Desarrollo", "test" => "Pruebas", "prod" => "Producción", _ => key };

    private async Task<TenantDto> ToDtoAsync(Guid id, CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw AppException.NotFound();
        var domains = await db.TenantDomains.AsNoTracking().Where(x => x.TenantId == id).OrderBy(x => x.Domain).Select(x => new TenantDomainDto(x.Domain, x.Verified)).ToListAsync(cancellationToken);
        var envs = await db.TenantEnvironments.AsNoTracking().Where(x => x.TenantId == id).OrderBy(x => x.Key).Select(x => x.Key).ToListAsync(cancellationToken);
        var products = await db.TenantProducts.AsNoTracking().Where(x => x.TenantId == id && x.Enabled).OrderBy(x => x.ProductKey).Select(x => x.ProductKey).ToListAsync(cancellationToken);
        var members = await db.Memberships.AsNoTracking().CountAsync(x => x.TenantId == id, cancellationToken);
        return new TenantDto(tenant.Id, tenant.Key, tenant.Name, tenant.Status.ToString(), tenant.Language, tenant.TimeZone, tenant.LogoUrl, tenant.PrimaryColor,
            domains, envs, products, tenant.SuspendedReason, members);
    }
}
