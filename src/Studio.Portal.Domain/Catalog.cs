namespace Studio.Portal.Domain;

public enum ProductSecurityStatus
{
    /// <summary>El producto valida tokens del portal en todas sus rutas y su API.</summary>
    Verified = 1,
    /// <summary>Aún sin seguridad integrada: sus publicaciones no se abren desde el portal.</summary>
    Pending = 2
}

/// <summary>Producto del ecosistema (Forms, BRM, BI, Workflow, IA). Cada uno mantiene su ciclo de despliegue.</summary>
public sealed class Product
{
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string Icon { get; set; } = "◇";
    public ProductSecurityStatus SecurityStatus { get; set; } = ProductSecurityStatus.Pending;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Herramienta de diseño o administración de un producto. Requiere un permiso específico.</summary>
public sealed class ProductTool
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string ProductKey { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    public required string RequiredPermission { get; set; }
    public required string DestinationKey { get; set; }
    public string RelativePath { get; set; } = "/";
}

/// <summary>Destino de un producto en un ambiente: origen HTTPS autorizado.</summary>
public sealed class ProductDestination
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Key { get; set; }
    public required string ProductKey { get; set; }
    public required string EnvironmentKey { get; set; }
    public required string BaseUrl { get; set; }
    public string HealthPath { get; set; } = "/health";
    public DateTimeOffset? LastCheckAt { get; set; }
    public string? LastCheckStatus { get; set; }
}

public sealed class TenantProduct
{
    public Guid TenantId { get; set; }
    public required string ProductKey { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Aplicación de negocio: agrupa publicaciones de uno o varios productos bajo un nombre comprensible.</summary>
public sealed class BusinessApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string Category { get; set; } = "General";
    public string Icon { get; set; } = "▣";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum PublicationStatus { Active = 1, Retired = 2 }

/// <summary>Publicación de un recurso en un tenant y ambiente. Apunta a una versión vigente.</summary>
public sealed class Publication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string EnvironmentKey { get; set; }
    public Guid ApplicationId { get; set; }
    public required string ProductKey { get; set; }
    public required string ResourceKey { get; set; }
    public PublicationStatus Status { get; set; } = PublicationStatus.Active;
    public Guid? CurrentVersionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public List<PublicationVersion> Versions { get; set; } = [];
    public BusinessApplication? Application { get; set; }
}

public sealed class PublicationVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PublicationId { get; set; }
    public Guid TenantId { get; set; }
    public required string Version { get; set; }
    public required string Title { get; set; }
    public required string DestinationKey { get; set; }
    public required string RelativePath { get; set; }
    public required string RequiredPermission { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
    public required string RegisteredBy { get; set; }
}

public sealed class UserFavorite
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public Guid PublicationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class UserRecent
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public Guid PublicationId { get; set; }
    public DateTimeOffset LastOpenedAt { get; set; }
}

public enum ServiceClientKind { Publisher = 1, ResourceApplication = 2 }

/// <summary>Vincula un cliente OIDC (client_credentials) con el producto al que representa.</summary>
public sealed class ServiceClientBinding
{
    public required string ClientId { get; set; }
    public required string ProductKey { get; set; }
    public ServiceClientKind Kind { get; set; } = ServiceClientKind.Publisher;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Valida rutas relativas de publicación: nunca un origen distinto al destino registrado.</summary>
public static class RelativePaths
{
    public static bool IsSafe(string path) =>
        path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\\')
        && !path.Contains("..", StringComparison.Ordinal) && !path.Contains(':', StringComparison.Ordinal)
        && path.Length <= 400 && path.All(c => !char.IsControl(c) && !char.IsWhiteSpace(c));

    public static Uri Combine(string baseUrl, string relativePath) =>
        new(new Uri(baseUrl.TrimEnd('/') + "/"), relativePath.TrimStart('/'));
}
