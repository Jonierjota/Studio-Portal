namespace Studio.Portal.Domain;

public enum UserStatus { Active = 1, Disabled = 2 }

public enum MembershipStatus { Invited = 1, Active = 2, Suspended = 3 }

public sealed class PortalUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Correo normalizado en minúsculas. Solo orienta el inicio de sesión; no vincula identidades externas.</summary>
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Active;
    public string? PasswordHash { get; set; }
    public DateTimeOffset? PasswordChangedAt { get; set; }
    public bool MustChangePassword { get; set; }
    public bool EmailVerified { get; set; }
    public bool MfaEnabled { get; set; }
    /// <summary>Secreto TOTP cifrado con Data Protection. Nunca se expone ni se audita.</summary>
    public string? MfaSecretProtected { get; set; }
    public long? MfaLastUsedStep { get; set; }
    /// <summary>Cambia cuando se invalida toda credencial (contraseña, suspensión, revocación global).</summary>
    public Guid SecurityStamp { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public uint RowVersion { get; set; }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

/// <summary>Identidad federada vinculada por emisor y sujeto estables, nunca por correo.</summary>
public sealed class ExternalIdentity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid ProviderId { get; set; }
    public required string Issuer { get; set; }
    public required string Subject { get; set; }
    public string? EmailAtLink { get; set; }
    public DateTimeOffset LinkedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
}

public sealed class Membership
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public MembershipStatus Status { get; set; } = MembershipStatus.Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public PortalUser? User { get; set; }
    public Tenant? Tenant { get; set; }
}

public sealed class Group
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    /// <summary>Identificador aprobado del grupo en el proveedor externo (nunca su nombre visible).</summary>
    public string? ExternalGroupId { get; set; }
    public Guid? ExternalProviderId { get; set; }
}

public sealed class GroupMember
{
    public Guid TenantId { get; set; }
    public Guid GroupId { get; set; }
    public Guid MembershipId { get; set; }
}

public enum PlatformRole { PlatformAdmin = 1, PlatformAuditor = 2 }

/// <summary>Rol de plataforma. No otorga acceso a información de negocio de ningún tenant.</summary>
public sealed class PlatformRoleAssignment
{
    public Guid UserId { get; set; }
    public PlatformRole Role { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}
