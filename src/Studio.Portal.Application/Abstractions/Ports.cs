using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Abstractions;

/// <summary>Persistencia del portal. Implementada por la infraestructura con EF Core sobre PostgreSQL.</summary>
public interface IPortalDb
{
    DbSet<Tenant> Tenants { get; }
    DbSet<TenantDomain> TenantDomains { get; }
    DbSet<TenantEnvironment> TenantEnvironments { get; }
    DbSet<PortalUser> Users { get; }
    DbSet<ExternalIdentity> ExternalIdentities { get; }
    DbSet<Membership> Memberships { get; }
    DbSet<Group> Groups { get; }
    DbSet<GroupMember> GroupMembers { get; }
    DbSet<PlatformRoleAssignment> PlatformRoles { get; }
    DbSet<Permission> PermissionCatalog { get; }
    DbSet<Role> Roles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<RoleAssignment> RoleAssignments { get; }
    DbSet<PortalSession> Sessions { get; }
    DbSet<OneTimeToken> OneTimeTokens { get; }
    DbSet<MfaRecoveryCode> MfaRecoveryCodes { get; }
    DbSet<LoginThrottle> LoginThrottles { get; }
    DbSet<SecurityPolicyVersion> PolicyVersions { get; }
    DbSet<IdentityProviderConfig> IdentityProviders { get; }
    DbSet<Product> Products { get; }
    DbSet<ProductTool> ProductTools { get; }
    DbSet<ProductDestination> ProductDestinations { get; }
    DbSet<TenantProduct> TenantProducts { get; }
    DbSet<BusinessApplication> Applications { get; }
    DbSet<Publication> Publications { get; }
    DbSet<PublicationVersion> PublicationVersions { get; }
    DbSet<UserFavorite> Favorites { get; }
    DbSet<UserRecent> Recents { get; }
    DbSet<ServiceClientBinding> ServiceClients { get; }
    DbSet<AuditEvent> AuditEvents { get; }
    DatabaseFacade Database { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Datos de la petición en curso, sin secretos.</summary>
public interface IRequestInfo
{
    string? IpAddress { get; }
    string? UserAgent { get; }
    string? CorrelationId { get; }
}

public sealed record EmailMessage(string To, string Subject, string Body);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Cifra secretos (MFA, clientes de proveedores) fuera del código. Implementado con Data Protection.</summary>
public interface ISecretProtector
{
    string Protect(string purpose, string plaintext);
    string Unprotect(string purpose, string protectedValue);
}

/// <summary>Verificación de contraseñas comprometidas sin enviar la clave en claro (k-anonimato).</summary>
public interface IBreachedPasswordChecker
{
    Task<bool> IsCompromisedAsync(string password, CancellationToken cancellationToken);
}

/// <summary>Revoca los tokens OIDC emitidos a aplicaciones para un usuario.</summary>
public interface ITokenRevoker
{
    Task RevokeUserTokensAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed class PortalOptions
{
    /// <summary>URL pública del portal (para enlaces de correo).</summary>
    public string PublicOrigin { get; set; } = "https://localhost:5443";
    public int AuditRetentionDays { get; set; } = 365;
    /// <summary>Permite destinos http://localhost (solo desarrollo).</summary>
    public bool AllowInsecureLocalDestinations { get; set; }
    /// <summary>Tiempo máximo de vida de los tokens de acceso a aplicaciones (propagación de permisos).</summary>
    public int AccessTokenMinutes { get; set; } = 5;
}
