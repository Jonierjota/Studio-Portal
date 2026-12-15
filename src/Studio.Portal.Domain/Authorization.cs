namespace Studio.Portal.Domain;

public enum PermissionLevel { Platform = 1, Tenant = 2 }

public sealed class Permission
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? ProductKey { get; set; }
    public PermissionLevel Level { get; set; } = PermissionLevel.Tenant;
    /// <summary>Permiso administrativo del portal: solo quien lo tiene puede otorgarlo.</summary>
    public bool IsAdministrative { get; set; }
}

public sealed class Role
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public bool CreatedFromTemplate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public List<RolePermission> Permissions { get; set; } = [];
}

public sealed class RolePermission
{
    public Guid TenantId { get; set; }
    public Guid RoleId { get; set; }
    public required string PermissionCode { get; set; }
}

/// <summary>Se serializa como texto ("Tenant", "Application"…), igual que lo envía el cliente.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ScopeType>))]
public enum ScopeType { Tenant = 1, Environment = 2, Application = 3, Project = 4, Resource = 5 }

/// <summary>Asignación de un rol a una membresía o a un grupo, con alcance.</summary>
public sealed class RoleAssignment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid RoleId { get; set; }
    public Guid? MembershipId { get; set; }
    public Guid? GroupId { get; set; }
    public ScopeType ScopeType { get; set; } = ScopeType.Tenant;
    /// <summary>"*" para todo el tenant; clave de ambiente, aplicación, proyecto o "producto:recurso".</summary>
    public string ScopeKey { get; set; } = "*";
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}

/// <summary>Contexto sobre el que se evalúa un permiso.</summary>
public sealed record AccessScope(string? Environment = null, string? Application = null, string? Project = null, string? Resource = null)
{
    public static readonly AccessScope Tenant = new();

    public bool Matches(ScopeType type, string key) => type switch
    {
        ScopeType.Tenant => true,
        ScopeType.Environment => Environment is not null && string.Equals(Environment, key, StringComparison.OrdinalIgnoreCase),
        ScopeType.Application => Application is not null && string.Equals(Application, key, StringComparison.OrdinalIgnoreCase),
        ScopeType.Project => Project is not null && string.Equals(Project, key, StringComparison.OrdinalIgnoreCase),
        ScopeType.Resource => Resource is not null && string.Equals(Resource, key, StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}
