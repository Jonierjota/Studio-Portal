using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record ThrottleKeys(string Account, string? Origin, string? Tenant)
{
    public static ThrottleKeys For(string email, string? ip, string? tenantKey) =>
        new("acct:" + PortalUser.NormalizeEmail(email), ip is null ? null : "ip:" + ip, tenantKey is null ? null : "tenant:" + tenantKey);

    public IEnumerable<string> All => new[] { Account, Origin, Tenant }.Where(x => x is not null)!;
}

/// <summary>
/// Bloqueo temporal y demora progresiva con contadores persistidos (compartidos entre instancias).
/// El origen y el tenant usan umbrales mayores para no bloquear redes compartidas.
/// </summary>
public sealed class ThrottleService(IPortalDb db, TimeProvider time)
{
    public const int OriginMultiplier = 4;
    public const int TenantMultiplier = 20;

    public async Task<DateTimeOffset?> LockedUntilAsync(ThrottleKeys keys, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var all = keys.All.ToList();
        return await db.LoginThrottles.AsNoTracking()
            .Where(x => all.Contains(x.Key) && x.LockedUntil != null && x.LockedUntil > now)
            .MaxAsync(x => x.LockedUntil, cancellationToken);
    }

    /// <summary>Demora antes de responder un fallo: 0 s hasta el tercer fallo, luego 1, 2, 4… hasta 8 s.</summary>
    public async Task<TimeSpan> DelayAsync(ThrottleKeys keys, CancellationToken cancellationToken)
    {
        var row = await db.LoginThrottles.AsNoTracking().SingleOrDefaultAsync(x => x.Key == keys.Account, cancellationToken);
        if (row is null || row.Failures < 3) return TimeSpan.Zero;
        return TimeSpan.FromSeconds(Math.Min(8, Math.Pow(2, row.Failures - 3)));
    }

    /// <summary>Registra un fallo; devuelve true si la cuenta quedó bloqueada en este intento.</summary>
    public async Task<bool> RegisterFailureAsync(ThrottleKeys keys, SecurityPolicySettings policy, CancellationToken cancellationToken)
    {
        var lockedAccount = false;
        foreach (var key in keys.All)
        {
            var threshold = key == keys.Account ? policy.MaxFailedAttempts
                : key == keys.Origin ? policy.MaxFailedAttempts * OriginMultiplier
                : policy.MaxFailedAttempts * TenantMultiplier;
            var locked = await IncrementAsync(key, threshold, policy, cancellationToken);
            if (key == keys.Account) lockedAccount = locked;
        }
        return lockedAccount;
    }

    public async Task ResetAccountAsync(string accountKey, CancellationToken cancellationToken)
    {
        await db.LoginThrottles.Where(x => x.Key == accountKey).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<bool> IncrementAsync(string key, int threshold, SecurityPolicySettings policy, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var now = time.GetUtcNow();
            var row = await db.LoginThrottles.SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
            if (row is null)
            {
                row = new LoginThrottle { Key = key, Failures = 0, WindowStartedAt = now, LastFailureAt = now };
                db.LoginThrottles.Add(row);
            }
            if (now - row.WindowStartedAt > TimeSpan.FromMinutes(policy.FailureWindowMinutes) && (row.LockedUntil is null || row.LockedUntil <= now))
            {
                row.Failures = 0;
                row.WindowStartedAt = now;
                row.LockedUntil = null;
            }
            row.Failures++;
            row.LastFailureAt = now;
            var lockedNow = false;
            if (row.Failures >= threshold && (row.LockedUntil is null || row.LockedUntil <= now))
            {
                row.LockedUntil = now.AddMinutes(policy.LockoutMinutes);
                lockedNow = true;
            }
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return lockedNow;
            }
            catch (DbUpdateException)
            {
                // Otra instancia actualizó el contador: se recarga y se reintenta.
                foreach (var entry in ((DbContext)db).ChangeTracker.Entries<LoginThrottle>().ToList()) entry.State = EntityState.Detached;
            }
        }
        return false;
    }
}
