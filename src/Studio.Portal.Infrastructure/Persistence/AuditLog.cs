using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;

namespace Studio.Portal.Infrastructure.Persistence;

/// <summary>
/// Escritura de auditoría encadenada. Un candado consultivo de PostgreSQL serializa el cálculo del hash
/// entre instancias; la tabla solo recibe inserciones (ver migración: trigger que impide UPDATE/DELETE).
/// </summary>
public sealed class AuditLog(PortalDbContext db, IRequestInfo request, TimeProvider time, ILogger<AuditLog> logger) : IAuditLog
{
    private const long ChainLock = 7_340_021;

    public async Task WriteAsync(AuditRecord record, CancellationToken cancellationToken)
    {
        var owns = db.Database.CurrentTransaction is null;
        var transaction = owns ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({ChainLock})", cancellationToken);
            var previous = await db.AuditEvents.AsNoTracking().OrderByDescending(x => x.Id).Select(x => x.Hash).FirstOrDefaultAsync(cancellationToken) ?? AuditHashing.Genesis;
            var now = time.GetUtcNow();
            // PostgreSQL guarda microsegundos: se trunca antes de calcular el hash para que la verificación coincida.
            var occurred = new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
            var entry = new AuditEvent
            {
                OccurredAt = occurred,
                TenantId = record.TenantId,
                ActorType = record.ActorType,
                ActorUserId = record.ActorUserId,
                ActorLabel = Truncate(record.ActorLabel, 254),
                Action = record.Action,
                ResourceType = record.ResourceType,
                ResourceId = Truncate(record.ResourceId, 200),
                Outcome = record.Outcome,
                CorrelationId = Truncate(request.CorrelationId, 64),
                IpAddress = request.IpAddress,
                DetailsJson = AuditHashing.SanitizeDetails(record.Details),
                PreviousHash = previous,
                Hash = ""
            };
            entry.Hash = AuditHashing.Compute(entry);
            db.AuditEvents.Add(entry);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            if (record.Action == AuditActions.LoginLocked)
                logger.LogWarning("Alerta de seguridad: bloqueo temporal de cuenta (evento {EventId}).", entry.Id);
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }
    }

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
