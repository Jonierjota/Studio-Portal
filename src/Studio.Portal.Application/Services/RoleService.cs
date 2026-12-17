using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record RoleDto(Guid Id, string Key, string Name, string? Description, bool IsActive, bool CreatedFromTemplate, IReadOnlyList<string> Permissions, int Assignments);

public sealed record RoleInput(string Key, string Name, string? Description, bool IsActive, string[] Permissions);

public sealed record PermissionDto(string Code, string Name, string? ProductKey, bool IsAdministrative, bool ProductEnabled);

public sealed record AssignInput(Guid? MembershipId, Guid? GroupId, Guid RoleId, ScopeType ScopeType, string? ScopeKey);

public sealed record GroupDto(Guid Id, string Key, string Name, string? ExternalGroupId, IReadOnlyList<Guid> MembershipIds, IReadOnlyList<AssignmentDto> Assignments);

public sealed record MemberRolesInput(Guid[] RoleIds);

public sealed record EffectiveAccessDto(Guid UserId, string Email, IReadOnlyList<EffectiveGrant> Grants, AccessDecision? Check);

/// <summary>
/// Roles editables, matriz de permisos y asignaciones con alcance. Impide el autoescalamiento (nadie modifica sus propias
/// asignaciones ni otorga permisos administrativos que no tiene) y la pérdida del último administrador.
/// </summary>
public sealed class RoleService(IPortalDb db, AccessService access, IAuditLog audit, TimeProvider time)
{
    public async Task<IReadOnlyList<RoleDto>> ListAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await EnsureAnyAsync(actor, tenantId, cancellationToken, Permissions.RolesManage, Permissions.UsersManage);
        var roles = await db.Roles.AsNoTracking().Include(x => x.Permissions).Where(x => x.TenantId == tenantId).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var counts = await db.RoleAssignments.AsNoTracking().Where(x => x.TenantId == tenantId).GroupBy(x => x.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return roles.Select(r => new RoleDto(r.Id, r.Key, r.Name, r.Description, r.IsActive, r.CreatedFromTemplate, r.Permissions.Select(p => p.PermissionCode).OrderBy(x => x).ToList(),
            counts.FirstOrDefault(c => c.Key == r.Id)?.Count ?? 0)).ToList();
    }

    public async Task<IReadOnlyList<PermissionDto>> PermissionCatalogAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await EnsureAnyAsync(actor, tenantId, cancellationToken, Permissions.RolesManage, Permissions.UsersManage);
        var enabled = await db.TenantProducts.AsNoTracking().Where(x => x.TenantId == tenantId && x.Enabled).Select(x => x.ProductKey).ToListAsync(cancellationToken);
        return Permissions.All.Where(p => p.Level == PermissionLevel.Tenant)
            .Select(p => new PermissionDto(p.Code, p.Name, p.ProductKey, p.IsAdministrative, p.ProductKey is null || enabled.Contains(p.ProductKey))).ToList();
    }

    public async Task<RoleDto> SaveAsync(Actor actor, Guid? roleId, RoleInput input, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        var codes = (input.Permissions ?? []).Distinct().ToList();
        var invalid = codes.Where(c => !Permissions.Exists(c) || Permissions.Get(c).Level != PermissionLevel.Tenant).ToList();
        if (invalid.Count > 0) throw AppException.Validation("Permisos no válidos: " + string.Join(", ", invalid));
        if (string.IsNullOrWhiteSpace(input.Name)) throw AppException.Validation("El nombre del rol es obligatorio.");

        Role role;
        if (roleId is null)
        {
            var key = Tenant.NormalizeKey(input.Key ?? "");
            if (!Tenant.IsValidKey(key)) throw AppException.Validation("La clave del rol debe tener de 3 a 40 letras minúsculas, números o guiones.");
            if (await db.Roles.AnyAsync(x => x.TenantId == tenantId && x.Key == key, cancellationToken)) throw AppException.Conflict("ROLE_KEY_TAKEN", "Ya existe un rol con esa clave.");
            role = new Role { TenantId = tenantId, Key = key, Name = input.Name.Trim(), CreatedAt = time.GetUtcNow() };
            db.Roles.Add(role);
        }
        else
        {
            role = await db.Roles.Include(x => x.Permissions).SingleOrDefaultAsync(x => x.Id == roleId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
            // Quien tiene asignado este rol no puede modificarlo (evita autoescalamiento indirecto).
            if (await ActorHoldsRoleAsync(actor, tenantId, role.Id, cancellationToken))
                throw AppException.Forbidden("No puedes modificar un rol que tienes asignado.");
        }

        var current = role.Permissions.Select(p => p.PermissionCode).ToHashSet();
        var added = codes.Where(c => !current.Contains(c)).ToList();
        await EnsureCanGrantAsync(actor, tenantId, added, cancellationToken);

        await GuardAdministrableAsync(tenantId, async () =>
        {
            role.Name = input.Name.Trim();
            role.Description = input.Description?.Trim();
            role.IsActive = input.IsActive;
            role.UpdatedAt = time.GetUtcNow();
            foreach (var removed in role.Permissions.Where(p => !codes.Contains(p.PermissionCode)).ToList())
            {
                role.Permissions.Remove(removed);
                db.RolePermissions.Remove(removed);
            }
            foreach (var code in added) db.RolePermissions.Add(new RolePermission { TenantId = tenantId, RoleId = role.Id, PermissionCode = code });
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        await audit.WriteAsync(new AuditRecord(AuditActions.RoleChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "role", ResourceId: role.Key,
            Details: new Dictionary<string, object?> { ["permissions"] = codes, ["active"] = input.IsActive }), cancellationToken);
        return (await ListAsync(actor, cancellationToken)).Single(x => x.Id == role.Id);
    }

    public async Task<Guid> AssignAsync(Actor actor, AssignInput input, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        return await AssignCoreAsync(actor, tenantId, input.MembershipId, input.GroupId, input.RoleId, input.ScopeType, input.ScopeKey ?? "*", skipEscalationChecks: false, cancellationToken);
    }

    internal async Task<Guid> AssignCoreAsync(Actor actor, Guid tenantId, Guid? membershipId, Guid? groupId, Guid roleId, ScopeType scopeType, string scopeKey,
        bool skipEscalationChecks, CancellationToken cancellationToken)
    {
        if (membershipId is null == groupId is null) throw AppException.Validation("Indica una membresía o un grupo, no ambos.");
        var role = await db.Roles.AsNoTracking().Include(x => x.Permissions).SingleOrDefaultAsync(x => x.Id == roleId && x.TenantId == tenantId, cancellationToken)
            ?? throw AppException.Validation("El rol no existe en la organización.");
        if (membershipId is { } mid && !await db.Memberships.AnyAsync(x => x.Id == mid && x.TenantId == tenantId, cancellationToken))
            throw AppException.Validation("La membresía no existe en la organización.");
        if (groupId is { } gid && !await db.Groups.AnyAsync(x => x.Id == gid && x.TenantId == tenantId, cancellationToken))
            throw AppException.Validation("El grupo no existe en la organización.");
        scopeKey = await ValidateScopeAsync(tenantId, scopeType, scopeKey, cancellationToken);

        if (!skipEscalationChecks)
        {
            if (await AffectsActorAsync(actor, tenantId, membershipId, groupId, cancellationToken))
                throw AppException.Forbidden("No puedes cambiar tus propias asignaciones.");
            await EnsureCanGrantAsync(actor, tenantId, role.Permissions.Select(p => p.PermissionCode), cancellationToken);
        }

        var duplicate = await db.RoleAssignments.AnyAsync(x => x.TenantId == tenantId && x.RoleId == roleId && x.MembershipId == membershipId && x.GroupId == groupId
                                                               && x.ScopeType == scopeType && x.ScopeKey == scopeKey, cancellationToken);
        if (duplicate) throw AppException.Conflict("ASSIGNMENT_EXISTS", "La asignación ya existe.");
        var assignment = new RoleAssignment
        {
            TenantId = tenantId, RoleId = roleId, MembershipId = membershipId, GroupId = groupId, ScopeType = scopeType, ScopeKey = scopeKey,
            CreatedAt = time.GetUtcNow(), CreatedBy = actor.Label
        };
        db.RoleAssignments.Add(assignment);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.AssignmentChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "role-assignment",
            ResourceId: assignment.Id.ToString(), Details: new Dictionary<string, object?> { ["role"] = role.Key, ["membershipId"] = membershipId, ["groupId"] = groupId, ["scope"] = $"{scopeType}:{scopeKey}", ["change"] = "added" }), cancellationToken);
        return assignment.Id;
    }

    public async Task RemoveAssignmentAsync(Actor actor, Guid assignmentId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        var assignment = await db.RoleAssignments.SingleOrDefaultAsync(x => x.Id == assignmentId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        if (await AffectsActorAsync(actor, tenantId, assignment.MembershipId, assignment.GroupId, cancellationToken))
            throw AppException.Forbidden("No puedes cambiar tus propias asignaciones.");
        await GuardAdministrableAsync(tenantId, async () =>
        {
            db.RoleAssignments.Remove(assignment);
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.AssignmentChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "role-assignment",
            ResourceId: assignmentId.ToString(), Details: new Dictionary<string, object?> { ["change"] = "removed" }), cancellationToken);
    }

    public async Task<EffectiveAccessDto> EffectiveAccessAsync(Actor actor, Guid userId, string? permission, AccessScope? scope, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        if (userId != actor.UserId) await EnsureAnyAsync(actor, tenantId, cancellationToken, Permissions.RolesManage, Permissions.UsersManage);
        var user = await (from m in db.Memberships join u in db.Users on m.UserId equals u.Id where m.TenantId == tenantId && u.Id == userId select u)
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? throw AppException.NotFound();
        var grants = await access.EffectiveAsync(userId, tenantId, cancellationToken);
        var check = permission is null ? null : await access.CheckAsync(userId, tenantId, permission, scope, cancellationToken);
        return new EffectiveAccessDto(userId, user.Email, grants, check);
    }

    /// <summary>
    /// Define los roles directos de alcance organización de una membresía (como el diálogo "Roles" de SAC). Conserva las asignaciones
    /// con alcance acotado y las heredadas de grupos. Aplica las mismas reglas que asignar y retirar uno a uno, en una sola transacción.
    /// </summary>
    public async Task SetMemberRolesAsync(Actor actor, Guid membershipId, MemberRolesInput input, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        if (!await db.Memberships.AnyAsync(x => x.Id == membershipId && x.TenantId == tenantId, cancellationToken)) throw AppException.NotFound();
        if (await AffectsActorAsync(actor, tenantId, membershipId, null, cancellationToken)) throw AppException.Forbidden("No puedes cambiar tus propias asignaciones.");
        var wanted = (input.RoleIds ?? []).Distinct().ToList();
        var roles = await db.Roles.AsNoTracking().Include(x => x.Permissions).Where(x => x.TenantId == tenantId && wanted.Contains(x.Id)).ToListAsync(cancellationToken);
        if (roles.Count != wanted.Count) throw AppException.Validation("Uno o más roles no existen en la organización.");
        var current = await db.RoleAssignments.Where(x => x.TenantId == tenantId && x.MembershipId == membershipId && x.ScopeType == ScopeType.Tenant).ToListAsync(cancellationToken);
        var toAdd = roles.Where(r => current.All(a => a.RoleId != r.Id)).ToList();
        var toRemove = current.Where(a => !wanted.Contains(a.RoleId)).ToList();
        if (toAdd.Any(r => !r.IsActive)) throw AppException.Validation("No puedes asignar un rol inactivo.");
        await EnsureCanGrantAsync(actor, tenantId, toAdd.SelectMany(r => r.Permissions.Select(p => p.PermissionCode)).Distinct(), cancellationToken);
        if (toAdd.Count == 0 && toRemove.Count == 0) return;

        var now = time.GetUtcNow();
        await GuardAdministrableAsync(tenantId, async () =>
        {
            db.RoleAssignments.RemoveRange(toRemove);
            foreach (var role in toAdd)
                db.RoleAssignments.Add(new RoleAssignment { TenantId = tenantId, RoleId = role.Id, MembershipId = membershipId, ScopeType = ScopeType.Tenant, ScopeKey = "*", CreatedAt = now, CreatedBy = actor.Label });
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
        var keys = await db.Roles.AsNoTracking().Where(x => x.TenantId == tenantId).ToDictionaryAsync(x => x.Id, x => x.Key, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.AssignmentChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "membership",
            ResourceId: membershipId.ToString(), Details: new Dictionary<string, object?>
            {
                ["added"] = toAdd.Select(r => r.Key).ToList(), ["removed"] = toRemove.Select(a => keys.GetValueOrDefault(a.RoleId, a.RoleId.ToString())).ToList(), ["scope"] = "Tenant:*"
            }), cancellationToken);
    }

    /// <summary>Elimina un rol sin asignaciones. Los roles en uso se desactivan o se retiran primero de las personas y grupos.</summary>
    public async Task DeleteAsync(Actor actor, Guid roleId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        var role = await db.Roles.Include(x => x.Permissions).SingleOrDefaultAsync(x => x.Id == roleId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        var assignments = await db.RoleAssignments.CountAsync(x => x.TenantId == tenantId && x.RoleId == roleId, cancellationToken);
        if (assignments > 0) throw AppException.Conflict("ROLE_IN_USE", $"El rol tiene {assignments} asignaciones. Retíralas o desactiva el rol.");
        db.RolePermissions.RemoveRange(role.Permissions);
        db.Roles.Remove(role);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.RoleChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "role", ResourceId: role.Key,
            Details: new Dictionary<string, object?> { ["change"] = "deleted" }), cancellationToken);
    }

    // ---------- Grupos ----------

    /// <summary>Elimina un grupo; sus asignaciones de rol desaparecen con él (siempre que el tenant conserve un administrador).</summary>
    public async Task DeleteGroupAsync(Actor actor, Guid groupId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        var group = await db.Groups.SingleOrDefaultAsync(x => x.Id == groupId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        if (await AffectsActorAsync(actor, tenantId, null, groupId, cancellationToken) && await db.RoleAssignments.AnyAsync(x => x.GroupId == groupId, cancellationToken))
            throw AppException.Forbidden("No puedes eliminar un grupo con roles al que perteneces.");
        await GuardAdministrableAsync(tenantId, async () =>
        {
            db.RoleAssignments.RemoveRange(await db.RoleAssignments.Where(x => x.TenantId == tenantId && x.GroupId == groupId).ToListAsync(cancellationToken));
            db.GroupMembers.RemoveRange(await db.GroupMembers.Where(x => x.TenantId == tenantId && x.GroupId == groupId).ToListAsync(cancellationToken));
            db.Groups.Remove(group);
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.RoleChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "group", ResourceId: group.Key,
            Details: new Dictionary<string, object?> { ["change"] = "deleted" }), cancellationToken);
    }

    public async Task<IReadOnlyList<GroupDto>> ListGroupsAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await EnsureAnyAsync(actor, tenantId, cancellationToken, Permissions.RolesManage, Permissions.UsersManage);
        var groups = await db.Groups.AsNoTracking().Where(x => x.TenantId == tenantId).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var members = await db.GroupMembers.AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync(cancellationToken);
        var assignments = await (from a in db.RoleAssignments.AsNoTracking()
                                 join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
                                 where a.TenantId == tenantId && a.GroupId != null
                                 select new { a, r.Key, r.Name }).ToListAsync(cancellationToken);
        return groups.Select(g => new GroupDto(g.Id, g.Key, g.Name, g.ExternalGroupId, members.Where(m => m.GroupId == g.Id).Select(m => m.MembershipId).ToList(),
            assignments.Where(x => x.a.GroupId == g.Id).Select(x => new AssignmentDto(x.a.Id, x.a.RoleId, x.Key, x.Name, x.a.ScopeType.ToString(), x.a.ScopeKey, g.Name)).ToList())).ToList();
    }

    public async Task<Guid> SaveGroupAsync(Actor actor, Guid? groupId, string key, string name, string? externalGroupId, Guid[] membershipIds, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.RolesManage, audit, cancellationToken);
        Group group;
        if (groupId is null)
        {
            var normalized = Tenant.NormalizeKey(key ?? "");
            if (!Tenant.IsValidKey(normalized)) throw AppException.Validation("Clave de grupo no válida.");
            if (await db.Groups.AnyAsync(x => x.TenantId == tenantId && x.Key == normalized, cancellationToken)) throw AppException.Conflict("GROUP_KEY_TAKEN", "Ya existe un grupo con esa clave.");
            if (string.IsNullOrWhiteSpace(name)) throw AppException.Validation("El nombre del grupo es obligatorio.");
            group = new Group { TenantId = tenantId, Key = normalized, Name = name.Trim() };
            db.Groups.Add(group);
        }
        else group = await db.Groups.SingleOrDefaultAsync(x => x.Id == groupId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        group.Name = string.IsNullOrWhiteSpace(name) ? group.Name : name.Trim();
        group.ExternalGroupId = string.IsNullOrWhiteSpace(externalGroupId) ? null : externalGroupId.Trim();

        var wanted = membershipIds.Distinct().ToList();
        var valid = await db.Memberships.Where(x => x.TenantId == tenantId && wanted.Contains(x.Id)).Select(x => x.Id).ToListAsync(cancellationToken);
        if (valid.Count != wanted.Count) throw AppException.Validation("Hay membresías que no pertenecen a la organización.");
        var existing = await db.GroupMembers.Where(x => x.GroupId == group.Id).ToListAsync(cancellationToken);
        var changing = existing.Select(x => x.MembershipId).Except(wanted).Concat(wanted.Except(existing.Select(x => x.MembershipId))).ToList();
        var actorMembership = await db.Memberships.Where(x => x.TenantId == tenantId && x.UserId == actor.UserId).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken);
        if (actorMembership is { } am && changing.Contains(am) && await db.RoleAssignments.AnyAsync(x => x.GroupId == group.Id, cancellationToken))
            throw AppException.Forbidden("No puedes cambiar tu propia pertenencia a un grupo con roles.");
        await GuardAdministrableAsync(tenantId, async () =>
        {
            db.GroupMembers.RemoveRange(existing.Where(x => !wanted.Contains(x.MembershipId)));
            foreach (var id in wanted.Where(id => existing.All(x => x.MembershipId != id)))
                db.GroupMembers.Add(new GroupMember { TenantId = tenantId, GroupId = group.Id, MembershipId = id });
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.RoleChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "group", ResourceId: group.Key,
            Details: new Dictionary<string, object?> { ["members"] = wanted.Count }), cancellationToken);
        return group.Id;
    }

    // ---------- Reglas ----------

    /// <summary>Ejecuta el cambio en una transacción y lo deshace si el tenant queda sin administrador habilitado.</summary>
    public async Task GuardAdministrableAsync(Guid tenantId, Func<Task> change, CancellationToken cancellationToken)
    {
        var hadAdmin = await CountAdministratorsAsync(tenantId, cancellationToken) > 0;
        var owns = db.Database.CurrentTransaction is null;
        var transaction = owns ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            await change();
            if (hadAdmin && await CountAdministratorsAsync(tenantId, cancellationToken) == 0)
            {
                if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
                transaction = null;
                ((DbContext)db).ChangeTracker.Clear();
                throw AppException.Conflict("LAST_ADMINISTRATOR", "El cambio dejaría la organización sin administrador habilitado.");
            }
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }
    }

    public async Task<int> CountAdministratorsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var members = await db.Memberships.AsNoTracking().Where(x => x.TenantId == tenantId && x.Status == MembershipStatus.Active && x.User!.Status == UserStatus.Active)
            .Select(x => x.UserId).ToListAsync(cancellationToken);
        var count = 0;
        foreach (var userId in members)
        {
            var permissions = await access.TenantWidePermissionsAsync(userId, tenantId, cancellationToken);
            if (RoleTemplates.AdministrationCore.All(permissions.Contains)) count++;
        }
        return count;
    }

    private async Task EnsureCanGrantAsync(Actor actor, Guid tenantId, IEnumerable<string> codes, CancellationToken cancellationToken)
    {
        var administrative = codes.Where(c => Permissions.Exists(c) && Permissions.Get(c).IsAdministrative).ToList();
        if (administrative.Count == 0) return;
        var held = await access.TenantWidePermissionsAsync(actor.UserId, tenantId, cancellationToken);
        var missing = administrative.Where(c => !held.Contains(c)).ToList();
        if (missing.Count > 0)
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, tenantId, actor.UserId, actor.Label, ResourceType: "escalation",
                Details: new Dictionary<string, object?> { ["permissions"] = missing }), cancellationToken);
            throw AppException.Forbidden("No puedes otorgar permisos administrativos que no tienes: " + string.Join(", ", missing));
        }
    }

    private async Task<bool> AffectsActorAsync(Actor actor, Guid tenantId, Guid? membershipId, Guid? groupId, CancellationToken cancellationToken)
    {
        var actorMembership = await db.Memberships.AsNoTracking().Where(x => x.TenantId == tenantId && x.UserId == actor.UserId).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken);
        if (actorMembership is null) return false;
        if (membershipId == actorMembership) return true;
        return groupId is { } gid && await db.GroupMembers.AnyAsync(x => x.GroupId == gid && x.MembershipId == actorMembership, cancellationToken);
    }

    private async Task<bool> ActorHoldsRoleAsync(Actor actor, Guid tenantId, Guid roleId, CancellationToken cancellationToken)
    {
        var grants = await access.EffectiveAsync(actor.UserId, tenantId, cancellationToken);
        var key = await db.Roles.Where(x => x.Id == roleId).Select(x => x.Key).SingleAsync(cancellationToken);
        return grants.Any(g => g.RoleKey == key);
    }

    private async Task<string> ValidateScopeAsync(Guid tenantId, ScopeType type, string key, CancellationToken cancellationToken)
    {
        key = (key ?? "*").Trim();
        switch (type)
        {
            case ScopeType.Tenant:
                return "*";
            case ScopeType.Environment:
                if (!await db.TenantEnvironments.AnyAsync(x => x.TenantId == tenantId && x.Key == key, cancellationToken)) throw AppException.Validation("El ambiente no existe.");
                return key;
            case ScopeType.Application:
                if (!await db.Applications.AnyAsync(x => x.TenantId == tenantId && x.Key == key, cancellationToken)) throw AppException.Validation("La aplicación no existe.");
                return key;
            case ScopeType.Project:
            case ScopeType.Resource:
                if (key.Length is < 1 or > 200 || key == "*") throw AppException.Validation("Indica el proyecto o recurso.");
                return key;
            default:
                throw AppException.Validation("Alcance no válido.");
        }
    }

    private async Task EnsureAnyAsync(Actor actor, Guid tenantId, CancellationToken cancellationToken, params string[] permissions)
    {
        foreach (var permission in permissions)
            if (await access.HasAsync(actor.UserId, tenantId, permission, cancellationToken)) return;
        await access.EnsureAsync(actor.UserId, tenantId, permissions[0], audit, cancellationToken);
    }
}
