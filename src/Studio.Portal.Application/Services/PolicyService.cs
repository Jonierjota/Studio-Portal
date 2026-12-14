using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record PolicyView(SecurityPolicySettings Baseline, SecurityPolicySettings? TenantOverride, SecurityPolicySettings Effective, int? BaselineVersion, int? TenantVersion);

public sealed record PolicyHistoryItem(int Version, DateTimeOffset CreatedAt, string CreatedBy, string Reason, int? RestoredFromVersion, SecurityPolicySettings Settings);

/// <summary>Política versionada: base de plataforma más excepciones por tenant que solo pueden reforzar los mínimos.</summary>
public sealed class PolicyService(IPortalDb db, IAuditLog audit, TimeProvider time)
{
    public async Task<SecurityPolicySettings> BaselineAsync(CancellationToken cancellationToken) =>
        (await LatestAsync(null, cancellationToken))?.Settings ?? SecurityPolicySettings.Default;

    public async Task<SecurityPolicySettings> EffectiveAsync(Guid? tenantId, CancellationToken cancellationToken)
    {
        var baseline = await BaselineAsync(cancellationToken);
        if (tenantId is null) return baseline;
        var tenant = await LatestAsync(tenantId, cancellationToken);
        return SecurityPolicySettings.Effective(baseline, tenant?.Settings);
    }

    /// <summary>La más estricta entre la base y todos los tenants donde el usuario tiene membresía activa.</summary>
    public async Task<SecurityPolicySettings> StrictestForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var effective = await BaselineAsync(cancellationToken);
        var tenantIds = await db.Memberships.AsNoTracking().Where(x => x.UserId == userId && x.Status == MembershipStatus.Active).Select(x => x.TenantId).ToListAsync(cancellationToken);
        foreach (var tenantId in tenantIds)
        {
            var tenant = await LatestAsync(tenantId, cancellationToken);
            if (tenant is null) continue;
            var merged = SecurityPolicySettings.Effective(effective, tenant.Settings);
            // AllowLocal/AllowSocial dependen del tenant activo: no se combinan entre tenants.
            effective = merged with { AllowLocalAccounts = effective.AllowLocalAccounts, AllowSocialLogin = effective.AllowSocialLogin };
        }
        return effective;
    }

    public async Task<PolicyView> ViewAsync(Guid? tenantId, CancellationToken cancellationToken)
    {
        var baseline = await LatestAsync(null, cancellationToken);
        var tenant = tenantId is null ? null : await LatestAsync(tenantId, cancellationToken);
        var baseSettings = baseline?.Settings ?? SecurityPolicySettings.Default;
        return new PolicyView(baseSettings, tenant?.Settings, SecurityPolicySettings.Effective(baseSettings, tenant?.Settings), baseline?.Version, tenant?.Version);
    }

    public async Task<IReadOnlyList<PolicyHistoryItem>> HistoryAsync(Guid? tenantId, CancellationToken cancellationToken) =>
        await db.PolicyVersions.AsNoTracking().Where(x => x.TenantId == tenantId).OrderByDescending(x => x.Version)
            .Select(x => new PolicyHistoryItem(x.Version, x.CreatedAt, x.CreatedBy, x.Reason, x.RestoredFromVersion, x.Settings))
            .ToListAsync(cancellationToken);

    public async Task<PolicyView> SaveAsync(Actor actor, Guid? tenantId, SecurityPolicySettings settings, string reason, CancellationToken cancellationToken, int? restoredFrom = null)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5) throw AppException.Validation("Indica el motivo del cambio (mínimo 5 caracteres).");
        var errors = tenantId is null
            ? settings.ValidateLimits()
            : settings.ValidateOnlyStrengthens(await BaselineAsync(cancellationToken));
        if (errors.Count > 0) throw AppException.Validation("La política no es válida.", [.. errors]);

        var current = await LatestAsync(tenantId, cancellationToken);
        var version = new SecurityPolicyVersion
        {
            TenantId = tenantId,
            Version = (current?.Version ?? 0) + 1,
            Settings = settings,
            CreatedAt = time.GetUtcNow(),
            CreatedBy = actor.Label,
            Reason = reason.Trim(),
            RestoredFromVersion = restoredFrom
        };
        db.PolicyVersions.Add(version);
        await audit.WriteAsync(new AuditRecord(AuditActions.PolicyChanged, AuditOutcome.Success, tenantId, actor.UserId, actor.Label,
            ResourceType: tenantId is null ? "platform-policy" : "tenant-policy", ResourceId: version.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Details: new Dictionary<string, object?> { ["reason"] = version.Reason, ["restoredFrom"] = restoredFrom }), cancellationToken);
        return await ViewAsync(tenantId, cancellationToken);
    }

    public async Task<PolicyView> RestoreAsync(Actor actor, Guid? tenantId, int version, string reason, CancellationToken cancellationToken)
    {
        var target = await db.PolicyVersions.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Version == version, cancellationToken)
            ?? throw AppException.NotFound("La versión no existe.");
        return await SaveAsync(actor, tenantId, target.Settings, reason, cancellationToken, version);
    }

    private Task<SecurityPolicyVersion?> LatestAsync(Guid? tenantId, CancellationToken cancellationToken) =>
        db.PolicyVersions.AsNoTracking().Where(x => x.TenantId == tenantId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(cancellationToken);
}
