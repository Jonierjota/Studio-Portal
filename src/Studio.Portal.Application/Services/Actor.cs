namespace Studio.Portal.Application.Services;

/// <summary>Quién ejecuta la operación, resuelto en el servidor a partir de la sesión (nunca de la petición).</summary>
public sealed record Actor(Guid UserId, Guid SessionId, Guid? TenantId, string Label)
{
    public Guid RequireTenant() => TenantId ?? throw new Abstractions.AppException(409, "TENANT_REQUIRED", "Selecciona una organización para continuar.");
}
