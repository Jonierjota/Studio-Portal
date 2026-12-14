using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record AccessDecision(bool Allowed, string Reason, IReadOnlyList<string> Sources)
{
    public static AccessDecision Deny(string reason) => new(false, reason, []);
}

public sealed record EffectiveGrant(string Permission, string RoleKey, string RoleName, string Via, ScopeType ScopeType, string ScopeKey);

/// <summary>
/// Evaluación de autorización (RBAC con alcance). Deniega por defecto y exige, en este orden: tenant activo,
/// membresía activa, permiso existente de nivel tenant, producto habilitado y una asignación aplicable.
/// El estado se lee de la base en cada operación: un parámetro o cabecera nunca otorga acceso.
/// </summary>
public sealed class AccessService(IPortalDb db)
{
    public async Task<AccessDecision> CheckAsync(Guid userId, Guid tenantId, string permission, AccessScope? scope, CancellationToken cancellationToken)
    {
        scope ??= AccessScope.Tenant;
        if (!Permissions.Exists(permission)) return AccessDecision.Deny("El permiso no existe.");
        var definition = Permissions.Get(permission);
        if (definition.Level != PermissionLevel.Tenant) return AccessDecision.Deny("Es un permiso de plataforma.");

        var tenant = await db.Tenants.AsNoTracking().Where(x => x.Id == tenantId).Select(x => new { x.Status }).SingleOrDefaultAsync(cancellationToken);
        if (tenant is null) return AccessDecision.Deny("El tenant no existe.");
        if (tenant.Status != TenantStatus.Active) return AccessDecision.Deny("El tenant está suspendido.");

        var membership = await db.Memberships.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.UserId == userId)
            .Select(x => new { x.Id, x.Status, UserStatus = x.User!.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (membership is null) return AccessDecision.Deny("No perteneces a este tenant.");
        if (membership.Status != MembershipStatus.Active || membership.UserStatus != UserStatus.Active)
            return AccessDecision.Deny("La membresía no está activa.");

        if (definition.ProductKey is { } product)
        {
            var enabled = await db.TenantProducts.AsNoTracking().AnyAsync(x => x.TenantId == tenantId && x.ProductKey == product && x.Enabled, cancellationToken)
                && await db.Products.AsNoTracking().AnyAsync(x => x.Key == product && x.IsActive, cancellationToken);
            if (!enabled) return AccessDecision.Deny($"El producto {product} no está habilitado en el tenant.");
        }

        var grants = await GrantsAsync(tenantId, membership.Id, cancellationToken);
        var matching = grants.Where(g => g.Permission == permission && scope.Matches(g.ScopeType, g.ScopeKey)).ToList();
        return matching.Count == 0
            ? AccessDecision.Deny("Ningún rol asignado otorga este permiso en el alcance solicitado.")
            : new AccessDecision(true, "Permitido.", matching.Select(Describe).Distinct().ToList());
    }

    public async Task<bool> HasAsync(Guid userId, Guid tenantId, string permission, CancellationToken cancellationToken, AccessScope? scope = null) =>
        (await CheckAsync(userId, tenantId, permission, scope, cancellationToken)).Allowed;

    public async Task EnsureAsync(Guid userId, Guid tenantId, string permission, IAuditLog audit, CancellationToken cancellationToken, AccessScope? scope = null)
    {
        var decision = await CheckAsync(userId, tenantId, permission, scope, cancellationToken);
        if (decision.Allowed) return;
        await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, tenantId, userId,
            ResourceType: "permission", ResourceId: permission, Details: new Dictionary<string, object?> { ["reason"] = decision.Reason }), cancellationToken);
        throw AppException.Forbidden();
    }

    /// <summary>Permisos efectivos de la membresía con su origen (rol, directo o grupo, alcance).</summary>
    public async Task<IReadOnlyList<EffectiveGrant>> EffectiveAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken)
    {
        var membership = await db.Memberships.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.UserId == userId && x.Status == MembershipStatus.Active && x.User!.Status == UserStatus.Active
                        && x.Tenant!.Status == TenantStatus.Active)
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken);
        if (membership is null) return [];
        var enabledProducts = await db.TenantProducts.AsNoTracking().Where(x => x.TenantId == tenantId && x.Enabled).Select(x => x.ProductKey).ToListAsync(cancellationToken);
        var grants = await GrantsAsync(tenantId, membership.Value, cancellationToken);
        return grants.Where(g => Permissions.Get(g.Permission).ProductKey is not { } p || enabledProducts.Contains(p)).ToList();
    }

    /// <summary>Permisos con alcance de tenant completo, usados para el menú y los tokens.</summary>
    public async Task<IReadOnlySet<string>> TenantWidePermissionsAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken) =>
        (await EffectiveAsync(userId, tenantId, cancellationToken)).Where(g => g.ScopeType == ScopeType.Tenant).Select(g => g.Permission).ToHashSet(StringComparer.Ordinal);

    public async Task<IReadOnlySet<string>> AnyScopePermissionsAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken) =>
        (await EffectiveAsync(userId, tenantId, cancellationToken)).Select(g => g.Permission).ToHashSet(StringComparer.Ordinal);

    public Task<bool> HasPlatformRoleAsync(Guid userId, PlatformRole role, CancellationToken cancellationToken) =>
        db.PlatformRoles.AsNoTracking().AnyAsync(x => x.UserId == userId && x.Role == role && db.Users.Any(u => u.Id == userId && u.Status == UserStatus.Active), cancellationToken);

    public async Task<IReadOnlySet<string>> PlatformPermissionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var roles = await db.PlatformRoles.AsNoTracking().Where(x => x.UserId == userId).Select(x => x.Role).ToListAsync(cancellationToken);
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (roles.Contains(PlatformRole.PlatformAdmin))
        {
            result.UnionWith([Permissions.PlatformTenantsManage, Permissions.PlatformSecurityManage, Permissions.PlatformCatalogManage, Permissions.PlatformAuditRead]);
        }
        if (roles.Contains(PlatformRole.PlatformAuditor)) result.Add(Permissions.PlatformAuditRead);
        return result;
    }

    public async Task EnsurePlatformAsync(Guid userId, string permission, IAuditLog audit, CancellationToken cancellationToken)
    {
        if ((await PlatformPermissionsAsync(userId, cancellationToken)).Contains(permission)) return;
        await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, null, userId,
            ResourceType: "permission", ResourceId: permission), cancellationToken);
        throw AppException.Forbidden();
    }

    /// <summary>¿El usuario es administrador en algún tenant o en la plataforma? (para exigir MFA).</summary>
    public async Task<bool> IsAdministratorAnywhereAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await db.PlatformRoles.AsNoTracking().AnyAsync(x => x.UserId == userId, cancellationToken)) return true;
        var adminCodes = Permissions.All.Where(p => p.IsAdministrative && p.Level == PermissionLevel.Tenant && p.Code != Permissions.AuditRead && p.Code != Permissions.AuditExport)
            .Select(p => p.Code).ToList();
        var memberships = db.Memberships.Where(m => m.UserId == userId && m.Status == MembershipStatus.Active);
        return await (
            from assignment in db.RoleAssignments
            join permission in db.RolePermissions on new { assignment.TenantId, assignment.RoleId } equals new { permission.TenantId, permission.RoleId }
            join role in db.Roles on assignment.RoleId equals role.Id
            where role.IsActive && adminCodes.Contains(permission.PermissionCode)
                  && (memberships.Any(m => m.Id == assignment.MembershipId)
                      || db.GroupMembers.Any(gm => gm.GroupId == assignment.GroupId && memberships.Any(m => m.Id == gm.MembershipId)))
            select assignment.Id).AnyAsync(cancellationToken);
    }

    private async Task<List<EffectiveGrant>> GrantsAsync(Guid tenantId, Guid membershipId, CancellationToken cancellationToken)
    {
        var groupIds = await db.GroupMembers.AsNoTracking().Where(x => x.TenantId == tenantId && x.MembershipId == membershipId).Select(x => x.GroupId).ToListAsync(cancellationToken);
        var rows = await (
            from assignment in db.RoleAssignments.AsNoTracking()
            join role in db.Roles.AsNoTracking() on new { assignment.TenantId, Id = assignment.RoleId } equals new { role.TenantId, role.Id }
            join permission in db.RolePermissions.AsNoTracking() on new { role.TenantId, RoleId = role.Id } equals new { permission.TenantId, permission.RoleId }
            join grp in db.Groups.AsNoTracking() on assignment.GroupId equals grp.Id into groups
            from grp in groups.DefaultIfEmpty()
            where assignment.TenantId == tenantId && role.IsActive
                  && (assignment.MembershipId == membershipId || (assignment.GroupId != null && groupIds.Contains(assignment.GroupId ?? Guid.Empty)))
            select new { permission.PermissionCode, role.Key, role.Name, GroupName = grp != null ? grp.Name : null, assignment.ScopeType, assignment.ScopeKey })
            .ToListAsync(cancellationToken);
        return rows.Where(r => Permissions.Exists(r.PermissionCode))
            .Select(r => new EffectiveGrant(r.PermissionCode, r.Key, r.Name, r.GroupName is null ? "Asignación directa" : $"Grupo {r.GroupName}", r.ScopeType, r.ScopeKey))
            .ToList();
    }

    private static string Describe(EffectiveGrant g) =>
        $"Rol {g.RoleName} ({g.Via}, alcance {g.ScopeType}{(g.ScopeKey == "*" ? "" : ":" + g.ScopeKey)})";
}
