using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

/// <summary>Registro de auditoría a escribir. Los detalles se sanean: nunca contraseñas, códigos, tokens ni secretos.</summary>
public sealed record AuditRecord(
    string Action,
    AuditOutcome Outcome,
    Guid? TenantId = null,
    Guid? ActorUserId = null,
    string? ActorLabel = null,
    ActorType ActorType = ActorType.User,
    string? ResourceType = null,
    string? ResourceId = null,
    IReadOnlyDictionary<string, object?>? Details = null);

public interface IAuditLog
{
    /// <summary>Agrega el evento a la cadena y lo persiste de inmediato (incluye los cambios pendientes del contexto).</summary>
    Task WriteAsync(AuditRecord record, CancellationToken cancellationToken);
}

public static class AuditHashing
{
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";

    private static readonly string[] SensitiveFragments =
        ["password", "contrasena", "contraseña", "secret", "token", "otp", "code", "codigo", "código", "key", "cookie", "authorization", "credential", "hash"];

    public static string? SanitizeDetails(IReadOnlyDictionary<string, object?>? details)
    {
        if (details is null || details.Count == 0) return null;
        var safe = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in details)
        {
            var lower = key.ToLowerInvariant();
            safe[key] = SensitiveFragments.Any(lower.Contains) ? "[omitido]" : value;
        }
        return JsonSerializer.Serialize(safe);
    }

    public static string Compute(AuditEvent e)
    {
        var canonical = string.Join('|',
            e.PreviousHash,
            e.OccurredAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            e.TenantId?.ToString() ?? "",
            ((int)e.ActorType).ToString(System.Globalization.CultureInfo.InvariantCulture),
            e.ActorUserId?.ToString() ?? "",
            e.ActorLabel ?? "",
            e.Action,
            e.ResourceType ?? "",
            e.ResourceId ?? "",
            ((int)e.Outcome).ToString(System.Globalization.CultureInfo.InvariantCulture),
            e.CorrelationId ?? "",
            e.IpAddress ?? "",
            e.DetailsJson ?? "");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
