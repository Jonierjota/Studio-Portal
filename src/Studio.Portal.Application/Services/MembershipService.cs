using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Security;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record MemberDto(Guid MembershipId, Guid UserId, string Email, string DisplayName, string Status, string UserStatus, bool MfaEnabled,
    bool Locked, IReadOnlyList<AssignmentDto> Assignments, IReadOnlyList<string> Groups);

public sealed record AssignmentDto(Guid Id, Guid RoleId, string RoleKey, string RoleName, string ScopeType, string ScopeKey, string? GroupName);

public sealed record InviteInput(string Email, string? DisplayName, string[]? RoleKeys);

public sealed record InvitationResult(Guid MembershipId, Guid UserId, bool EmailSent);

public sealed record MemberUpdateInput(string DisplayName);

/// <summary>Usuarios y membresías del tenant activo del administrador.</summary>
public sealed class MembershipService(IPortalDb db, AccessService access, RoleService roles, IAuditLog audit, IEmailSender email,
    ITokenRevoker tokens, Microsoft.Extensions.Options.IOptions<AuthOptions> authOptions, Microsoft.Extensions.Options.IOptions<PortalOptions> portal, TimeProvider time)
{
    public async Task<IReadOnlyList<MemberDto>> ListAsync(Actor actor, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var now = time.GetUtcNow();
        var members = await db.Memberships.AsNoTracking().Include(x => x.User).Where(x => x.TenantId == tenantId).OrderBy(x => x.User!.DisplayName).ToListAsync(cancellationToken);
        var assignments = await (from a in db.RoleAssignments.AsNoTracking()
                                 join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
                                 join g in db.Groups.AsNoTracking() on a.GroupId equals g.Id into gs
                                 from g in gs.DefaultIfEmpty()
                                 where a.TenantId == tenantId
                                 select new { a, r.Key, r.Name, GroupName = g != null ? g.Name : null }).ToListAsync(cancellationToken);
        var groupMembers = await (from gm in db.GroupMembers.AsNoTracking() join g in db.Groups.AsNoTracking() on gm.GroupId equals g.Id
                                  where gm.TenantId == tenantId select new { gm.MembershipId, gm.GroupId, g.Name }).ToListAsync(cancellationToken);
        var emails = members.Select(m => "acct:" + m.User!.Email).ToList();
        var locked = await db.LoginThrottles.AsNoTracking().Where(x => emails.Contains(x.Key) && x.LockedUntil > now).Select(x => x.Key).ToListAsync(cancellationToken);
        return members.Select(m =>
        {
            var groupsOfMember = groupMembers.Where(g => g.MembershipId == m.Id).ToList();
            var list = assignments.Where(x => x.a.MembershipId == m.Id || (x.a.GroupId != null && groupsOfMember.Any(g => g.GroupId == x.a.GroupId)))
                .Select(x => new AssignmentDto(x.a.Id, x.a.RoleId, x.Key, x.Name, x.a.ScopeType.ToString(), x.a.ScopeKey, x.GroupName)).ToList();
            return new MemberDto(m.Id, m.UserId, m.User!.Email, m.User.DisplayName, m.Status.ToString(), m.User.Status.ToString(), m.User.MfaEnabled,
                locked.Contains("acct:" + m.User.Email), list, groupsOfMember.Select(g => g.Name).ToList());
        }).ToList();
    }

    public Task<InvitationResult> InviteAsync(Actor actor, InviteInput input, CancellationToken cancellationToken) =>
        InviteCoreAsync(actor, actor.RequireTenant(), input, platform: false, cancellationToken);

    /// <summary>La plataforma puede invitar al administrador de un tenant (vía de recuperación administrativa).</summary>
    public async Task<InvitationResult> InviteTenantAdminAsync(Actor actor, Guid tenantId, string emailInput, string? displayName, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformTenantsManage, audit, cancellationToken);
        return await InviteCoreAsync(actor, tenantId, new InviteInput(emailInput, displayName, [RoleTemplates.TenantAdmin]), platform: true, cancellationToken);
    }

    private async Task<InvitationResult> InviteCoreAsync(Actor actor, Guid tenantId, InviteInput input, bool platform, CancellationToken cancellationToken)
    {
        if (!platform) await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var normalized = PortalUser.NormalizeEmail(input.Email ?? "");
        if (!AuthService.IsEmail(normalized)) throw AppException.Validation("Ingresa un correo válido.");
        var tenant = await db.Tenants.SingleOrDefaultAsync(x => x.Id == tenantId, cancellationToken) ?? throw AppException.NotFound();
        var now = time.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == normalized, cancellationToken);
        if (user is null)
        {
            user = new PortalUser { Email = normalized, DisplayName = string.IsNullOrWhiteSpace(input.DisplayName) ? normalized : input.DisplayName.Trim(), CreatedAt = now };
            db.Users.Add(user);
        }
        var membership = await db.Memberships.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.UserId == user.Id, cancellationToken);
        if (membership is not null && membership.Status == MembershipStatus.Active && !platform)
            throw AppException.Conflict("ALREADY_MEMBER", "El usuario ya pertenece a la organización.");
        if (membership is null)
        {
            membership = new Membership { TenantId = tenantId, UserId = user.Id, Status = MembershipStatus.Invited, CreatedAt = now };
            db.Memberships.Add(membership);
        }
        await db.SaveChangesAsync(cancellationToken);

        foreach (var roleKey in (input.RoleKeys ?? []).Distinct())
        {
            var role = await db.Roles.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Key == roleKey, cancellationToken)
                ?? throw AppException.Validation($"El rol {roleKey} no existe.");
            await roles.AssignCoreAsync(actor, tenantId, membership.Id, null, role.Id, ScopeType.Tenant, "*", skipEscalationChecks: platform, cancellationToken);
        }

        await SendInvitationAsync(tenant, user, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.InvitationCreated, AuditOutcome.Success, tenantId, actor.UserId, actor.Label,
            ResourceType: "membership", ResourceId: membership.Id.ToString(), Details: new Dictionary<string, object?> { ["email"] = normalized, ["roles"] = input.RoleKeys }), cancellationToken);
        return new InvitationResult(membership.Id, user.Id, true);
    }

    public async Task SetStatusAsync(Actor actor, Guid membershipId, MembershipStatus status, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var membership = await db.Memberships.SingleOrDefaultAsync(x => x.Id == membershipId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        if (membership.UserId == actor.UserId) throw AppException.Forbidden("No puedes cambiar el estado de tu propia membresía.");
        if (status == MembershipStatus.Invited) throw AppException.Validation("Estado no válido.");
        await roles.GuardAdministrableAsync(tenantId, async () =>
        {
            membership.Status = status;
            membership.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
        if (status == MembershipStatus.Suspended) await tokens.RevokeUserTokensAsync(membership.UserId, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.MembershipChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label,
            ResourceType: "membership", ResourceId: membershipId.ToString(), Details: new Dictionary<string, object?> { ["status"] = status.ToString() }), cancellationToken);
    }

    public async Task UnlockAsync(Actor actor, Guid userId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var user = await (from m in db.Memberships join u in db.Users on m.UserId equals u.Id where m.TenantId == tenantId && u.Id == userId select u)
            .SingleOrDefaultAsync(cancellationToken) ?? throw AppException.NotFound();
        await db.LoginThrottles.Where(x => x.Key == "acct:" + user.Email).ExecuteDeleteAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.AccountUnlocked, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "user", ResourceId: userId.ToString()), cancellationToken);
    }

    /// <summary>Corrige el nombre visible. Solo si la persona pertenece únicamente a esta organización (evita afectar otros tenants).</summary>
    public async Task UpdateAsync(Actor actor, Guid membershipId, MemberUpdateInput input, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var membership = await db.Memberships.Include(x => x.User).SingleOrDefaultAsync(x => x.Id == membershipId && x.TenantId == tenantId, cancellationToken)
            ?? throw AppException.NotFound();
        var name = (input.DisplayName ?? "").Trim();
        if (name.Length is < 2 or > 120) throw AppException.Validation("El nombre debe tener entre 2 y 120 caracteres.");
        if (await db.Memberships.AnyAsync(x => x.UserId == membership.UserId && x.TenantId != tenantId, cancellationToken))
            throw AppException.Conflict("USER_SHARED", "La persona pertenece a otras organizaciones: solo ella puede cambiar su nombre desde su perfil.");
        var previous = membership.User!.DisplayName;
        membership.User.DisplayName = name;
        membership.User.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.MembershipChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "user",
            ResourceId: membership.UserId.ToString(), Details: new Dictionary<string, object?> { ["change"] = "display-name", ["previous"] = previous, ["current"] = name }), cancellationToken);
    }

    /// <summary>Retira a la persona de la organización: borra su membresía, sus asignaciones y su pertenencia a grupos, y revoca sus tokens.</summary>
    public async Task RemoveAsync(Actor actor, Guid membershipId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var membership = await db.Memberships.Include(x => x.User).SingleOrDefaultAsync(x => x.Id == membershipId && x.TenantId == tenantId, cancellationToken)
            ?? throw AppException.NotFound();
        if (membership.UserId == actor.UserId) throw AppException.Forbidden("No puedes retirarte a ti mismo de la organización.");
        var email = membership.User!.Email;
        await roles.GuardAdministrableAsync(tenantId, async () =>
        {
            db.RoleAssignments.RemoveRange(await db.RoleAssignments.Where(x => x.TenantId == tenantId && x.MembershipId == membershipId).ToListAsync(cancellationToken));
            db.GroupMembers.RemoveRange(await db.GroupMembers.Where(x => x.TenantId == tenantId && x.MembershipId == membershipId).ToListAsync(cancellationToken));
            db.Memberships.Remove(membership);
            await db.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
        await db.OneTimeTokens.Where(x => x.UserId == membership.UserId && x.TenantId == tenantId && x.Purpose == OneTimeTokenPurpose.Invitation && x.ConsumedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        await tokens.RevokeUserTokensAsync(membership.UserId, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.MembershipChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "membership",
            ResourceId: membershipId.ToString(), Details: new Dictionary<string, object?> { ["change"] = "removed", ["email"] = email }), cancellationToken);
    }

    /// <summary>Emite un enlace nuevo para una invitación pendiente; los anteriores dejan de servir.</summary>
    public async Task ResendInvitationAsync(Actor actor, Guid membershipId, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.UsersManage, audit, cancellationToken);
        var membership = await db.Memberships.Include(x => x.User).Include(x => x.Tenant)
            .SingleOrDefaultAsync(x => x.Id == membershipId && x.TenantId == tenantId, cancellationToken) ?? throw AppException.NotFound();
        if (membership.Status != MembershipStatus.Invited) throw AppException.Conflict("NOT_INVITED", "La persona ya aceptó la invitación.");
        await db.OneTimeTokens.Where(x => x.UserId == membership.UserId && x.TenantId == tenantId && x.Purpose == OneTimeTokenPurpose.Invitation && x.ConsumedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        await SendInvitationAsync(membership.Tenant!, membership.User!, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.InvitationCreated, AuditOutcome.Success, tenantId, actor.UserId, actor.Label,
            ResourceType: "membership", ResourceId: membershipId.ToString(), Details: new Dictionary<string, object?> { ["email"] = membership.User!.Email, ["resent"] = true }), cancellationToken);
    }

    private async Task SendInvitationAsync(Tenant tenant, PortalUser user, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var token = Tokens.New();
        db.OneTimeTokens.Add(new OneTimeToken
        {
            Purpose = OneTimeTokenPurpose.Invitation, TokenHash = Tokens.Hash(token), UserId = user.Id, TenantId = tenant.Id, Email = user.Email,
            CreatedAt = now, ExpiresAt = now.AddDays(authOptions.Value.InvitationDays)
        });
        await db.SaveChangesAsync(cancellationToken);
        var link = $"{portal.Value.PublicOrigin.TrimEnd('/')}/invitacion#token={token}";
        await email.SendAsync(new EmailMessage(user.Email, $"Te invitaron a {tenant.Name} en Studio Portal",
            $"Recibiste una invitación para unirte a {tenant.Name}. El enlace vence en {authOptions.Value.InvitationDays} días y sirve una sola vez:\n\n{link}"), cancellationToken);
    }
}
