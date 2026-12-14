namespace Studio.Portal.Domain;

public enum IdentityProviderKind { Oidc = 1, EntraId = 2, AdFs = 3, Google = 4, MicrosoftAccount = 5, Saml2 = 6, Negotiate = 7 }

public enum IdentityProviderStatus { Draft = 1, Tested = 2, Active = 3, Disabled = 4 }

public enum ProvisioningMode
{
    /// <summary>Solo entra quien tenga invitación aceptada o identidad ya vinculada.</summary>
    InvitationOnly = 1,
    /// <summary>Crea la membresía si el correo pertenece a un dominio verificado del tenant y el emisor lo marca verificado.</summary>
    VerifiedDomain = 2
}

/// <summary>Proveedor de identidad configurado por tenant.</summary>
public sealed class IdentityProviderConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public required string Key { get; set; }
    public required string DisplayName { get; set; }
    public IdentityProviderKind Kind { get; set; } = IdentityProviderKind.Oidc;
    public IdentityProviderStatus Status { get; set; } = IdentityProviderStatus.Draft;
    public required string Authority { get; set; }
    public required string ClientId { get; set; }
    public string? ClientSecretProtected { get; set; }
    public string Scopes { get; set; } = "openid profile email";
    public ProvisioningMode Provisioning { get; set; } = ProvisioningMode.InvitationOnly;
    /// <summary>JSON: identificador externo del grupo → clave del grupo del tenant.</summary>
    public string GroupMappingsJson { get; set; } = "{}";
    /// <summary>Exigido por el tenant: los usuarios de sus dominios no pueden usar cuenta local.</summary>
    public bool Enforced { get; set; }
    public string? RequiredAcr { get; set; }
    public string? PreviousConfigJson { get; set; }
    public DateTimeOffset? LastTestAt { get; set; }
    public string? LastTestResult { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
