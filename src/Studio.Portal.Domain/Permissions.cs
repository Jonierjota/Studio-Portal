namespace Studio.Portal.Domain;

/// <summary>Catálogo de permisos. Los códigos son estables: los productos los consultan en sus tokens.</summary>
public static class Permissions
{
    // Plataforma (no dan acceso a datos de negocio de ningún tenant).
    public const string PlatformTenantsManage = "portal.platform.tenants.manage";
    public const string PlatformSecurityManage = "portal.platform.security.manage";
    public const string PlatformCatalogManage = "portal.platform.catalog.manage";
    public const string PlatformAuditRead = "portal.platform.audit.read";

    // Administración del tenant.
    public const string SecurityManage = "portal.security.manage";
    public const string UsersManage = "portal.users.manage";
    public const string RolesManage = "portal.roles.manage";
    public const string IdentityProvidersManage = "portal.idp.manage";
    public const string CatalogManage = "portal.catalog.manage";
    public const string PublicationsManage = "portal.publications.manage";
    public const string AuditRead = "portal.audit.read";
    public const string AuditExport = "portal.audit.export";

    // Productos.
    public const string FormsDesign = "forms.design";
    public const string FormsSubmit = "forms.submit";
    public const string FormsPublish = "forms.publish";
    public const string BiView = "bi.view";
    public const string BiDesign = "bi.design";
    public const string BiPublish = "bi.publish";
    public const string BrmDesign = "brm.design";
    public const string BrmPublish = "brm.publish";
    public const string BrmExecute = "brm.execute";
    public const string WorkflowDesign = "workflow.design";
    public const string WorkflowApprove = "workflow.approve";
    public const string WorkflowOperate = "workflow.operate";
    public const string IaUse = "ia.use";
    public const string IaManage = "ia.manage";

    public static readonly IReadOnlyList<Permission> All =
    [
        P(PlatformTenantsManage, "Administrar organizaciones", null, PermissionLevel.Platform, true),
        P(PlatformSecurityManage, "Administrar política base de seguridad", null, PermissionLevel.Platform, true),
        P(PlatformCatalogManage, "Administrar productos y destinos", null, PermissionLevel.Platform, true),
        P(PlatformAuditRead, "Consultar auditoría de plataforma", null, PermissionLevel.Platform, true),
        P(SecurityManage, "Administrar seguridad del tenant", null, PermissionLevel.Tenant, true),
        P(UsersManage, "Administrar usuarios y membresías", null, PermissionLevel.Tenant, true),
        P(RolesManage, "Administrar roles y asignaciones", null, PermissionLevel.Tenant, true),
        P(IdentityProvidersManage, "Administrar proveedores de identidad", null, PermissionLevel.Tenant, true),
        P(CatalogManage, "Administrar catálogo de aplicaciones", null, PermissionLevel.Tenant, true),
        P(PublicationsManage, "Administrar publicaciones", null, PermissionLevel.Tenant, true),
        P(AuditRead, "Consultar auditoría", null, PermissionLevel.Tenant, true),
        P(AuditExport, "Exportar auditoría", null, PermissionLevel.Tenant, true),
        P(FormsDesign, "Diseñar formularios", "studio-forms"),
        P(FormsSubmit, "Diligenciar formularios", "studio-forms"),
        P(FormsPublish, "Publicar formularios", "studio-forms"),
        P(BiView, "Consultar tableros", "studio-bi"),
        P(BiDesign, "Diseñar tableros", "studio-bi"),
        P(BiPublish, "Publicar tableros", "studio-bi"),
        P(BrmDesign, "Diseñar reglas", "studio-brm"),
        P(BrmPublish, "Publicar reglas", "studio-brm"),
        P(BrmExecute, "Ejecutar reglas", "studio-brm"),
        P(WorkflowDesign, "Modelar procesos", "studio-workflow"),
        P(WorkflowApprove, "Aprobar tareas", "studio-workflow"),
        P(WorkflowOperate, "Operar procesos", "studio-workflow"),
        P(IaUse, "Usar capacidades de IA", "studio-ia"),
        P(IaManage, "Administrar agentes de IA", "studio-ia"),
    ];

    private static readonly HashSet<string> Codes = All.Select(x => x.Code).ToHashSet(StringComparer.Ordinal);

    public static bool Exists(string code) => Codes.Contains(code);

    public static Permission Get(string code) => All.Single(x => x.Code == code);

    private static Permission P(string code, string name, string? product, PermissionLevel level = PermissionLevel.Tenant, bool admin = false) =>
        new() { Code = code, Name = name, ProductKey = product, Level = level, IsAdministrative = admin };
}

/// <summary>Plantillas de los roles iniciales; se copian a cada tenant y allí son editables.</summary>
public static class RoleTemplates
{
    public const string TenantAdmin = "tenant-admin";
    public const string Designer = "designer";
    public const string Publisher = "publisher";
    public const string Operator = "operator";
    public const string BusinessUser = "business-user";
    public const string Auditor = "auditor";

    public sealed record Template(string Key, string Name, string Description, string[] Permissions);

    public static readonly IReadOnlyList<Template> All =
    [
        new(TenantAdmin, "Administrador de tenant", "Administra usuarios, roles, seguridad y catálogo del tenant. No recibe permisos de negocio.",
            [Domain.Permissions.SecurityManage, Domain.Permissions.UsersManage, Domain.Permissions.RolesManage, Domain.Permissions.IdentityProvidersManage,
             Domain.Permissions.CatalogManage, Domain.Permissions.PublicationsManage, Domain.Permissions.AuditRead]),
        new(Designer, "Diseñador", "Construye formularios, reglas, tableros y procesos. No publica.",
            [Domain.Permissions.FormsDesign, Domain.Permissions.BiDesign, Domain.Permissions.BrmDesign, Domain.Permissions.WorkflowDesign]),
        new(Publisher, "Publicador", "Publica versiones de recursos ya diseñados.",
            [Domain.Permissions.FormsPublish, Domain.Permissions.BiPublish, Domain.Permissions.BrmPublish, Domain.Permissions.PublicationsManage]),
        new(Operator, "Operador", "Opera procesos y ejecuta reglas e IA autorizadas.",
            [Domain.Permissions.WorkflowOperate, Domain.Permissions.BrmExecute, Domain.Permissions.IaUse]),
        new(BusinessUser, "Usuario de negocio", "Diligencia formularios, consulta tableros y aprueba tareas.",
            [Domain.Permissions.FormsSubmit, Domain.Permissions.BiView, Domain.Permissions.WorkflowApprove, Domain.Permissions.IaUse]),
        new(Auditor, "Auditor", "Consulta y exporta la auditoría del tenant.",
            [Domain.Permissions.AuditRead, Domain.Permissions.AuditExport]),
    ];

    /// <summary>Permisos que mantienen administrable un tenant: debe quedar al menos una membresía activa con todos ellos.</summary>
    public static readonly string[] AdministrationCore = [Domain.Permissions.UsersManage, Domain.Permissions.RolesManage];
}
