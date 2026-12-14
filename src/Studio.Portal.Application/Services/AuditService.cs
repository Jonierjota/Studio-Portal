using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

public sealed record AuditQuery(DateTimeOffset? From, DateTimeOffset? To, string? Action, string? Outcome, string? Actor, int Page = 1, int PageSize = 50);

public sealed record AuditEventDto(long Id, DateTimeOffset OccurredAt, string? TenantKey, string ActorType, string? Actor, string Action, string? ResourceType,
    string? ResourceId, string Outcome, string? CorrelationId, string? IpAddress, string? Details);

public sealed record AuditPage(IReadOnlyList<AuditEventDto> Items, int Total, int Page, int PageSize);

public sealed record ChainVerification(bool Valid, long Checked, long? FirstInvalidId);

/// <summary>Consulta restringida de auditoría: el tenant solo ve sus eventos; la plataforma ve todo y verifica la cadena.</summary>
public sealed class AuditService(IPortalDb db, AccessService access, IAuditLog audit)
{
    public async Task<AuditPage> QueryAsync(Actor actor, bool platform, AuditQuery query, CancellationToken cancellationToken)
    {
        var source = await ScopeAsync(actor, platform, Permissions.AuditRead, cancellationToken);
        var filtered = Filter(source, query);
        var total = await filtered.CountAsync(cancellationToken);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var page = Math.Max(1, query.Page);
        var items = await filtered.OrderByDescending(x => x.Id).Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        return new AuditPage(await MapAsync(items, cancellationToken), total, page, size);
    }

    public async Task<string> ExportCsvAsync(Actor actor, AuditQuery query, CancellationToken cancellationToken)
    {
        var source = await ScopeAsync(actor, false, Permissions.AuditExport, cancellationToken);
        var items = await Filter(source, query).OrderBy(x => x.Id).Take(50_000).ToListAsync(cancellationToken);
        var rows = await MapAsync(items, cancellationToken);
        var csv = new StringBuilder("id,occurred_at_utc,tenant,actor_type,actor,action,resource_type,resource_id,outcome,correlation_id,ip\n");
        foreach (var e in rows)
        {
            csv.AppendJoin(',', e.Id.ToString(CultureInfo.InvariantCulture), e.OccurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), Csv(e.TenantKey), e.ActorType, Csv(e.Actor),
                Csv(e.Action), Csv(e.ResourceType), Csv(e.ResourceId), e.Outcome, Csv(e.CorrelationId), Csv(e.IpAddress)).Append('\n');
        }
        await audit.WriteAsync(new AuditRecord(AuditActions.AuditExported, AuditOutcome.Success, actor.TenantId, actor.UserId, actor.Label,
            Details: new Dictionary<string, object?> { ["rows"] = rows.Count }), cancellationToken);
        return csv.ToString();
    }

    /// <summary>Recalcula la cadena de hashes para detectar eventos alterados o eliminados.</summary>
    public async Task<ChainVerification> VerifyChainAsync(Actor actor, CancellationToken cancellationToken)
    {
        await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformAuditRead, audit, cancellationToken);
        return await VerifyAsync(db, cancellationToken);
    }

    public static async Task<ChainVerification> VerifyAsync(IPortalDb db, CancellationToken cancellationToken)
    {
        long checkedCount = 0;
        string? previous = null;
        long lastId = 0;
        while (true)
        {
            var batch = await db.AuditEvents.AsNoTracking().Where(x => x.Id > lastId).OrderBy(x => x.Id).Take(1000).ToListAsync(cancellationToken);
            if (batch.Count == 0) break;
            foreach (var e in batch)
            {
                if (previous is not null && e.PreviousHash != previous) return new ChainVerification(false, checkedCount, e.Id);
                if (AuditHashing.Compute(e) != e.Hash) return new ChainVerification(false, checkedCount, e.Id);
                previous = e.Hash;
                checkedCount++;
                lastId = e.Id;
            }
        }
        return new ChainVerification(true, checkedCount, null);
    }

    private async Task<IQueryable<AuditEvent>> ScopeAsync(Actor actor, bool platform, string permission, CancellationToken cancellationToken)
    {
        if (platform)
        {
            await access.EnsurePlatformAsync(actor.UserId, Permissions.PlatformAuditRead, audit, cancellationToken);
            return db.AuditEvents.AsNoTracking();
        }
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, permission, audit, cancellationToken);
        return db.AuditEvents.AsNoTracking().Where(x => x.TenantId == tenantId);
    }

    private static IQueryable<AuditEvent> Filter(IQueryable<AuditEvent> source, AuditQuery query)
    {
        if (query.From is { } from) source = source.Where(x => x.OccurredAt >= from);
        if (query.To is { } to) source = source.Where(x => x.OccurredAt <= to);
        if (!string.IsNullOrWhiteSpace(query.Action)) source = source.Where(x => x.Action.StartsWith(query.Action));
        if (Enum.TryParse<AuditOutcome>(query.Outcome, true, out var outcome)) source = source.Where(x => x.Outcome == outcome);
        if (!string.IsNullOrWhiteSpace(query.Actor)) source = source.Where(x => x.ActorLabel != null && x.ActorLabel.Contains(query.Actor));
        return source;
    }

    private async Task<IReadOnlyList<AuditEventDto>> MapAsync(List<AuditEvent> items, CancellationToken cancellationToken)
    {
        var tenantIds = items.Where(x => x.TenantId != null).Select(x => x.TenantId!.Value).Distinct().ToList();
        var keys = await db.Tenants.AsNoTracking().Where(x => tenantIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Key, cancellationToken);
        return items.Select(e => new AuditEventDto(e.Id, e.OccurredAt, e.TenantId is { } t && keys.TryGetValue(t, out var k) ? k : null, e.ActorType.ToString(), e.ActorLabel,
            e.Action, e.ResourceType, e.ResourceId, e.Outcome.ToString(), e.CorrelationId, e.IpAddress, e.DetailsJson)).ToList();
    }

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        // Evita inyección de fórmulas al abrir el CSV en hojas de cálculo.
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.Contains(',') || value.Contains('"') || value.Contains('\n') ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
