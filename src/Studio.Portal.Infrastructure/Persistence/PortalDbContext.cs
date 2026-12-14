using System.Text.Json;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Infrastructure.Persistence;

/// <summary>
/// Contexto EF Core del portal (esquema <c>portal</c>, nombres snake_case). Las relaciones dentro de un tenant usan
/// llaves compuestas (tenant_id, id) para que la base rechace asociaciones cruzadas entre tenants.
/// </summary>
public sealed class PortalDbContext(DbContextOptions<PortalDbContext> options) : DbContext(options), IPortalDb, IDataProtectionKeyContext
{
    public const string Schema = "portal";

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantDomain> TenantDomains => Set<TenantDomain>();
    public DbSet<TenantEnvironment> TenantEnvironments => Set<TenantEnvironment>();
    public DbSet<PortalUser> Users => Set<PortalUser>();
    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<PlatformRoleAssignment> PlatformRoles => Set<PlatformRoleAssignment>();
    public DbSet<Permission> PermissionCatalog => Set<Permission>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();
    public DbSet<PortalSession> Sessions => Set<PortalSession>();
    public DbSet<OneTimeToken> OneTimeTokens => Set<OneTimeToken>();
    public DbSet<MfaRecoveryCode> MfaRecoveryCodes => Set<MfaRecoveryCode>();
    public DbSet<LoginThrottle> LoginThrottles => Set<LoginThrottle>();
    public DbSet<SecurityPolicyVersion> PolicyVersions => Set<SecurityPolicyVersion>();
    public DbSet<IdentityProviderConfig> IdentityProviders => Set<IdentityProviderConfig>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductTool> ProductTools => Set<ProductTool>();
    public DbSet<ProductDestination> ProductDestinations => Set<ProductDestination>();
    public DbSet<TenantProduct> TenantProducts => Set<TenantProduct>();
    public DbSet<BusinessApplication> Applications => Set<BusinessApplication>();
    public DbSet<Publication> Publications => Set<Publication>();
    public DbSet<PublicationVersion> PublicationVersions => Set<PublicationVersion>();
    public DbSet<UserFavorite> Favorites => Set<UserFavorite>();
    public DbSet<UserRecent> Recents => Set<UserRecent>();
    public DbSet<ServiceClientBinding> ServiceClients => Set<ServiceClientBinding>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        // Las tablas de OpenIddict se registran con UseOpenIddict() en la configuración del contexto.
        b.UseOpenIddict();

        b.Entity<Tenant>(e =>
        {
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.TimeZone).HasMaxLength(60);
            e.Property(x => x.LogoUrl).HasMaxLength(400);
            e.Property(x => x.PrimaryColor).HasMaxLength(7);
            e.Property(x => x.SuspendedReason).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasMany(x => x.Domains).WithOne().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Environments).WithOne().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TenantDomain>(e =>
        {
            e.Property(x => x.Domain).HasMaxLength(200);
            e.HasIndex(x => new { x.TenantId, x.Domain }).IsUnique();
            // Un dominio verificado pertenece a un solo tenant.
            e.HasIndex(x => x.Domain).IsUnique().HasFilter("verified").HasDatabaseName("ux_tenant_domains_verified_domain");
        });
        b.Entity<TenantEnvironment>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(60);
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
        });

        b.Entity<PortalUser>(e =>
        {
            e.ToTable("users");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.DisplayName).HasMaxLength(160);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        b.Entity<ExternalIdentity>(e =>
        {
            e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
            e.Property(x => x.Issuer).HasMaxLength(400);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.EmailAtLink).HasMaxLength(254);
            e.HasOne<PortalUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<IdentityProviderConfig>().WithMany().HasForeignKey(x => x.ProviderId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Membership>(e =>
        {
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Group>(e =>
        {
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.ExternalGroupId).HasMaxLength(200);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<GroupMember>(e =>
        {
            e.HasKey(x => new { x.GroupId, x.MembershipId });
            e.HasOne<Group>().WithMany().HasForeignKey(x => new { x.TenantId, x.GroupId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MembershipId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PlatformRoleAssignment>(e =>
        {
            e.ToTable("platform_roles");
            e.HasKey(x => new { x.UserId, x.Role });
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
            e.HasOne<PortalUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Permission>(e =>
        {
            e.ToTable("permissions");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(80);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.ProductKey).HasMaxLength(40);
            e.Property(x => x.Level).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<Role>(e =>
        {
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Description).HasMaxLength(400);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => new { x.TenantId, x.RoleId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.PermissionCode });
            e.Property(x => x.PermissionCode).HasMaxLength(80);
            e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RoleAssignment>(e =>
        {
            e.Property(x => x.ScopeType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ScopeKey).HasMaxLength(200);
            e.Property(x => x.CreatedBy).HasMaxLength(254);
            e.HasIndex(x => new { x.TenantId, x.MembershipId });
            e.HasIndex(x => new { x.TenantId, x.GroupId });
            e.HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MembershipId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Group>().WithMany().HasForeignKey(x => new { x.TenantId, x.GroupId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_role_assignments_one_target", "(membership_id IS NULL) <> (group_id IS NULL)"));
        });

        b.Entity<PortalSession>(e =>
        {
            e.ToTable("sessions");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.RevokedAt });
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.AuthMethods).HasMaxLength(60);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(300);
            e.Property(x => x.RevokedReason).HasMaxLength(120);
            e.HasOne<PortalUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.ActiveTenantId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<OneTimeToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.Purpose, x.CreatedAt });
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(254);
        });
        b.Entity<MfaRecoveryCode>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CodeHash }).IsUnique();
            e.Property(x => x.CodeHash).HasMaxLength(64);
            e.HasOne<PortalUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<LoginThrottle>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(300);
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var settingsConverter = new ValueConverter<SecurityPolicySettings, string>(
            v => JsonSerializer.Serialize(v, json),
            v => JsonSerializer.Deserialize<SecurityPolicySettings>(v, json) ?? SecurityPolicySettings.Default);
        b.Entity<SecurityPolicyVersion>(e =>
        {
            e.ToTable("policy_versions");
            e.HasIndex(x => new { x.TenantId, x.Version }).IsUnique().AreNullsDistinct(false);
            e.Property(x => x.Settings).HasConversion(settingsConverter).HasColumnType("jsonb");
            e.Property(x => x.CreatedBy).HasMaxLength(254);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<IdentityProviderConfig>(e =>
        {
            e.ToTable("identity_providers");
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.Authority).HasMaxLength(400);
            e.Property(x => x.ClientId).HasMaxLength(200);
            e.Property(x => x.Scopes).HasMaxLength(300);
            e.Property(x => x.RequiredAcr).HasMaxLength(200);
            e.Property(x => x.LastTestResult).HasMaxLength(400);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Provisioning).HasConversion<string>().HasMaxLength(30);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Product>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Description).HasMaxLength(400);
            e.Property(x => x.Icon).HasMaxLength(8);
            e.Property(x => x.SecurityStatus).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<ProductTool>(e =>
        {
            e.HasIndex(x => new { x.ProductKey, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.RequiredPermission).HasMaxLength(80);
            e.Property(x => x.DestinationKey).HasMaxLength(100);
            e.Property(x => x.RelativePath).HasMaxLength(400);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductKey).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductDestination>(e =>
        {
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.EnvironmentKey).HasMaxLength(20);
            e.Property(x => x.BaseUrl).HasMaxLength(400);
            e.Property(x => x.HealthPath).HasMaxLength(200);
            e.Property(x => x.LastCheckStatus).HasMaxLength(200);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductKey).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TenantProduct>(e =>
        {
            e.HasKey(x => new { x.TenantId, x.ProductKey });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductKey).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<BusinessApplication>(e =>
        {
            e.ToTable("applications");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Description).HasMaxLength(400);
            e.Property(x => x.Category).HasMaxLength(60);
            e.Property(x => x.Icon).HasMaxLength(8);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Publication>(e =>
        {
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.EnvironmentKey, x.ProductKey, x.ResourceKey }).IsUnique();
            e.Property(x => x.EnvironmentKey).HasMaxLength(20);
            e.Property(x => x.ProductKey).HasMaxLength(40);
            e.Property(x => x.ResourceKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Application).WithMany().HasForeignKey(x => new { x.TenantId, x.ApplicationId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductKey).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(x => new { x.TenantId, x.PublicationId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PublicationVersion>(e =>
        {
            e.HasIndex(x => new { x.PublicationId, x.Version }).IsUnique();
            e.Property(x => x.Version).HasMaxLength(40);
            e.Property(x => x.Title).HasMaxLength(160);
            e.Property(x => x.DestinationKey).HasMaxLength(100);
            e.Property(x => x.RelativePath).HasMaxLength(400);
            e.Property(x => x.RequiredPermission).HasMaxLength(80);
            e.Property(x => x.RegisteredBy).HasMaxLength(200);
        });
        b.Entity<UserFavorite>(e =>
        {
            e.ToTable("favorites");
            e.HasKey(x => new { x.UserId, x.PublicationId });
            e.HasOne<Publication>().WithMany().HasForeignKey(x => new { x.TenantId, x.PublicationId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PortalUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<UserRecent>(e =>
        {
            e.ToTable("recents");
            e.HasKey(x => new { x.UserId, x.PublicationId });
            e.HasOne<Publication>().WithMany().HasForeignKey(x => new { x.TenantId, x.PublicationId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PortalUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ServiceClientBinding>(e =>
        {
            e.ToTable("service_clients");
            e.HasKey(x => x.ClientId);
            e.Property(x => x.ClientId).HasMaxLength(100);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductKey).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit_events");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasIndex(x => x.OccurredAt);
            e.HasIndex(x => new { x.TenantId, x.Id });
            e.HasIndex(x => x.Action);
            e.Property(x => x.ActorType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ActorLabel).HasMaxLength(254);
            e.Property(x => x.Action).HasMaxLength(80);
            e.Property(x => x.ResourceType).HasMaxLength(60);
            e.Property(x => x.ResourceId).HasMaxLength(200);
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.PreviousHash).HasMaxLength(64);
            e.Property(x => x.Hash).HasMaxLength(64);
        });
        b.Entity<DataProtectionKey>(e => e.ToTable("data_protection_keys"));
    }
}
