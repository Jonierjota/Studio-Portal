using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Security;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record SessionContext(PortalSession Session, PortalUser User, Tenant? ActiveTenant);

public sealed record SessionSummary(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt, DateTimeOffset AbsoluteExpiresAt, string? IpAddress, string? UserAgent, bool Current, string? TenantName);

/// <summary>Sesiones del servidor: inactividad, duración absoluta, límite de sesiones, rotación y revocación.</summary>
public sealed class SessionService(IPortalDb db, PolicyService policies, IRequestInfo request, ITokenRevoker tokens, TimeProvider time)
{
    private static readonly TimeSpan TouchInterval = TimeSpan.FromSeconds(60);

    public async Task<(PortalSession Session, string Token)> CreateAsync(PortalUser user, string authMethods, bool mfaRequired, Guid? tenantId, CancellationToken cancellationToken)
    {
        var policy = await policies.EffectiveAsync(tenantId, cancellationToken);
        var now = time.GetUtcNow();
        var active = await db.Sessions.Where(x => x.UserId == user.Id && x.RevokedAt == null && x.AbsoluteExpiresAt > now)
            .OrderBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        active = active.Where(x => x.IsActive(now)).ToList();
        foreach (var old in active.Take(Math.Max(0, active.Count - policy.MaxConcurrentSessions + 1)))
        {
            old.RevokedAt = now;
            old.RevokedReason = "Límite de sesiones simultáneas";
        }

        var token = Tokens.New();
        var session = new PortalSession
        {
            TokenHash = Tokens.Hash(token),
            UserId = user.Id,
            ActiveTenantId = tenantId,
            CreatedAt = now,
            LastSeenAt = now,
            AuthenticatedAt = now,
            AbsoluteExpiresAt = now.AddHours(policy.AbsoluteTimeoutHours),
            IdleTimeoutMinutes = policy.IdleTimeoutMinutes,
            AuthMethods = authMethods,
            MfaRequired = mfaRequired,
            UserSecurityStamp = user.SecurityStamp,
            IpAddress = request.IpAddress,
            UserAgent = Truncate(request.UserAgent, 300)
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
        return (session, token);
    }

    /// <summary>Valida la cookie en cada petición. Cualquier cambio de estado (usuario, tenant, membresía) se refleja de inmediato.</summary>
    public async Task<SessionContext?> ValidateAsync(string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = Tokens.Hash(token);
        var session = await db.Sessions.SingleOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);
        var now = time.GetUtcNow();
        if (session is null || !session.IsActive(now)) return null;
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == session.UserId, cancellationToken);
        if (user is null || user.Status != UserStatus.Active || user.SecurityStamp != session.UserSecurityStamp)
        {
            session.RevokedAt ??= now;
            session.RevokedReason ??= "Credenciales del usuario invalidadas";
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        Tenant? tenant = null;
        if (session.ActiveTenantId is { } tenantId)
        {
            tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == tenantId, cancellationToken);
            var membershipActive = await db.Memberships.AsNoTracking().AnyAsync(x => x.TenantId == tenantId && x.UserId == user.Id && x.Status == MembershipStatus.Active, cancellationToken);
            if (tenant is null || tenant.Status != TenantStatus.Active || !membershipActive)
            {
                // Se descarta el contexto del tenant: el usuario debe elegir otra organización.
                session.ActiveTenantId = null;
                tenant = null;
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        if (now - session.LastSeenAt >= TouchInterval)
        {
            session.LastSeenAt = now;
            await db.SaveChangesAsync(cancellationToken);
        }
        return new SessionContext(session, user, tenant);
    }

    /// <summary>Emite un identificador nuevo para la misma sesión (cambio de privilegios o de tenant).</summary>
    public async Task<string> RotateAsync(PortalSession session, CancellationToken cancellationToken)
    {
        var token = Tokens.New();
        session.TokenHash = Tokens.Hash(token);
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    public async Task RevokeAsync(Guid sessionId, string reason, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await db.Sessions.Where(x => x.Id == sessionId && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedReason, reason), cancellationToken);
    }

    /// <summary>Cierre global: revoca todas las sesiones y los tokens emitidos a aplicaciones.</summary>
    public async Task RevokeAllAsync(Guid userId, string reason, CancellationToken cancellationToken, Guid? except = null)
    {
        var now = time.GetUtcNow();
        await db.Sessions.Where(x => x.UserId == userId && x.RevokedAt == null && x.Id != except)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedReason, reason), cancellationToken);
        await tokens.RevokeUserTokensAsync(userId, cancellationToken);
    }

    public async Task<IReadOnlyList<SessionSummary>> ListAsync(Guid userId, Guid currentSessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var sessions = await db.Sessions.AsNoTracking().Where(x => x.UserId == userId && x.RevokedAt == null && x.AbsoluteExpiresAt > now)
            .OrderByDescending(x => x.LastSeenAt).ToListAsync(cancellationToken);
        var tenantIds = sessions.Where(x => x.ActiveTenantId != null).Select(x => x.ActiveTenantId!.Value).Distinct().ToList();
        var names = await db.Tenants.AsNoTracking().Where(x => tenantIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        return sessions.Where(x => x.IsActive(now))
            .Select(x => new SessionSummary(x.Id, x.CreatedAt, x.LastSeenAt, x.AbsoluteExpiresAt, x.IpAddress, x.UserAgent, x.Id == currentSessionId,
                x.ActiveTenantId is { } t && names.TryGetValue(t, out var n) ? n : null))
            .ToList();
    }

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
