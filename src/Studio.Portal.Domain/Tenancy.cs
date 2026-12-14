namespace Studio.Portal.Domain;

public enum TenantStatus { Active = 1, Suspended = 2 }

/// <summary>Organización cliente (tenant). No es una empresa interna: una empresa puede tener varios tenants.</summary>
public sealed class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Key { get; set; }
    public required string Name { get; set; }
    public TenantStatus Status { get; set; } = TenantStatus.Active;
    public string Language { get; set; } = "es-CO";
    public string TimeZone { get; set; } = "America/Bogota";
    public string? LogoUrl { get; set; }
    public string? PrimaryColor { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? SuspendedReason { get; set; }
    public uint RowVersion { get; set; }

    public List<TenantDomain> Domains { get; set; } = [];
    public List<TenantEnvironment> Environments { get; set; } = [];

    public static string NormalizeKey(string value) => value.Trim().ToLowerInvariant();

    public static bool IsValidKey(string value) =>
        value.Length is >= 3 and <= 40
        && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
        && !value.StartsWith('-') && !value.EndsWith('-');
}

public sealed class TenantDomain
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Domain { get; set; }
    public bool Verified { get; set; }
    public string? VerificationTokenHash { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
}

public sealed class TenantEnvironment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
}
