namespace Studio.Portal.Domain;

public enum AuditOutcome { Success = 1, Denied = 2, Failure = 3 }

public enum ActorType { User = 1, Service = 2, System = 3, Anonymous = 4 }

/// <summary>Evento de auditoría encadenado por hash (SHA-256) para detectar alteraciones.</summary>
public sealed class AuditEvent
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? TenantId { get; set; }
    public ActorType ActorType { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorLabel { get; set; }
    public required string Action { get; set; }
    public string? ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public AuditOutcome Outcome { get; set; }
    public string? CorrelationId { get; set; }
    public string? IpAddress { get; set; }
    public string? DetailsJson { get; set; }
    public required string PreviousHash { get; set; }
    public required string Hash { get; set; }
}

public static class AuditActions
{
    public const string LoginSucceeded = "auth.login.succeeded";
    public const string LoginFailed = "auth.login.failed";
    public const string LoginLocked = "auth.login.locked";
    public const string AccountUnlocked = "auth.account.unlocked";
    public const string Logout = "auth.logout";
    public const string LogoutGlobal = "auth.logout.global";
    public const string SessionRevoked = "auth.session.revoked";
    public const string Reauthenticated = "auth.reauthenticated";
    public const string RecoveryRequested = "auth.recovery.requested";
    public const string RecoveryCompleted = "auth.recovery.completed";
    public const string PasswordChanged = "auth.password.changed";
    public const string MfaEnrolled = "auth.mfa.enrolled";
    public const string MfaDisabled = "auth.mfa.disabled";
    public const string MfaFailed = "auth.mfa.failed";
    public const string MfaRecoveryCodeUsed = "auth.mfa.recovery_code_used";
    public const string TenantSwitched = "tenant.switched";
    public const string TenantCreated = "tenant.created";
    public const string TenantUpdated = "tenant.updated";
    public const string TenantSuspended = "tenant.suspended";
    public const string TenantActivated = "tenant.activated";
    public const string MembershipChanged = "membership.changed";
    public const string InvitationCreated = "membership.invited";
    public const string RoleChanged = "role.changed";
    public const string AssignmentChanged = "role.assignment.changed";
    public const string PolicyChanged = "policy.changed";
    public const string ProviderChanged = "idp.changed";
    public const string ExternalLinked = "idp.identity.linked";
    public const string ExternalRejected = "idp.identity.rejected";
    public const string PublicationRegistered = "publication.registered";
    public const string PublicationRetired = "publication.retired";
    public const string PublicationRolledBack = "publication.rolled_back";
    public const string AppearanceChanged = "platform.appearance.changed";
    public const string CatalogChanged = "catalog.changed";
    public const string AccessDenied = "access.denied";
    public const string BootstrapCompleted = "platform.bootstrap.completed";
    public const string AuditExported = "audit.exported";
    public const string AuditPurged = "audit.retention.purged";
    public const string TaskApproved = "workflow.task.approved";
}
