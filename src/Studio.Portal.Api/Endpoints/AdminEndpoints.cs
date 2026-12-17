using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;

namespace Studio.Portal.Api.Endpoints;

public sealed record StatusRequest(string Status);
public sealed record PolicySaveRequest(SecurityPolicySettings Settings, string Reason);
public sealed record RestoreRequest(string Reason);
public sealed record RollbackRequest(string Version);
public sealed record GroupRequest(string Key, string Name, string? ExternalGroupId, Guid[] MembershipIds);
public sealed record ActivateRequest(bool Enforce);

/// <summary>Administración del tenant activo. Cada servicio vuelve a validar el permiso en el servidor.</summary>
public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/v1/admin").WithTags("Administración del tenant").RequireAuthorization(Policies.Session);

        admin.MapGet("/members", async (HttpContext http, MembershipService s, CancellationToken ct) => Results.Ok(await s.ListAsync(http.Actor(), ct)));
        admin.MapPost("/members/invitations", async (InviteInput input, HttpContext http, MembershipService s, CancellationToken ct) => Results.Ok(await s.InviteAsync(http.Actor(), input, ct)));
        admin.MapPut("/members/{id:guid}/status", async (Guid id, StatusRequest request, HttpContext http, MembershipService s, CancellationToken ct) =>
        {
            if (!Enum.TryParse<MembershipStatus>(request.Status, true, out var status)) throw AppException.Validation("Estado no válido.");
            await s.SetStatusAsync(http.Actor(), id, status, ct);
            return Results.NoContent();
        });
        admin.MapPut("/members/{id:guid}", async (Guid id, MemberUpdateInput input, HttpContext http, MembershipService s, CancellationToken ct) =>
        {
            await s.UpdateAsync(http.Actor(), id, input, ct);
            return Results.NoContent();
        });
        admin.MapDelete("/members/{id:guid}", async (Guid id, HttpContext http, AuthService auth, MembershipService s, CancellationToken ct) =>
        {
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            await s.RemoveAsync(http.Actor(), id, ct);
            return Results.NoContent();
        });
        admin.MapPost("/members/{id:guid}/invitation", async (Guid id, HttpContext http, MembershipService s, CancellationToken ct) =>
        {
            await s.ResendInvitationAsync(http.Actor(), id, ct);
            return Results.NoContent();
        });
        admin.MapPut("/members/{id:guid}/roles", async (Guid id, MemberRolesInput input, HttpContext http, RoleService s, CancellationToken ct) =>
        {
            await s.SetMemberRolesAsync(http.Actor(), id, input, ct);
            return Results.NoContent();
        });
        admin.MapPost("/users/{id:guid}/unlock", async (Guid id, HttpContext http, MembershipService s, CancellationToken ct) =>
        {
            await s.UnlockAsync(http.Actor(), id, ct);
            return Results.NoContent();
        });

        admin.MapGet("/roles", async (HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(await s.ListAsync(http.Actor(), ct)));
        admin.MapGet("/permissions", async (HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(await s.PermissionCatalogAsync(http.Actor(), ct)));
        admin.MapPost("/roles", async (RoleInput input, HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(await s.SaveAsync(http.Actor(), null, input, ct)));
        admin.MapPut("/roles/{id:guid}", async (Guid id, RoleInput input, HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(await s.SaveAsync(http.Actor(), id, input, ct)));
        admin.MapDelete("/roles/{id:guid}", async (Guid id, HttpContext http, RoleService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(http.Actor(), id, ct);
            return Results.NoContent();
        });
        admin.MapPost("/assignments", async (AssignInput input, HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(new { id = await s.AssignAsync(http.Actor(), input, ct) }));
        admin.MapDelete("/assignments/{id:guid}", async (Guid id, HttpContext http, RoleService s, CancellationToken ct) =>
        {
            await s.RemoveAssignmentAsync(http.Actor(), id, ct);
            return Results.NoContent();
        });
        admin.MapGet("/groups", async (HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(await s.ListGroupsAsync(http.Actor(), ct)));
        admin.MapPost("/groups", async (GroupRequest r, HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(new { id = await s.SaveGroupAsync(http.Actor(), null, r.Key, r.Name, r.ExternalGroupId, r.MembershipIds, ct) }));
        admin.MapPut("/groups/{id:guid}", async (Guid id, GroupRequest r, HttpContext http, RoleService s, CancellationToken ct) => Results.Ok(new { id = await s.SaveGroupAsync(http.Actor(), id, r.Key, r.Name, r.ExternalGroupId, r.MembershipIds, ct) }));
        admin.MapDelete("/groups/{id:guid}", async (Guid id, HttpContext http, RoleService s, CancellationToken ct) =>
        {
            await s.DeleteGroupAsync(http.Actor(), id, ct);
            return Results.NoContent();
        });
        admin.MapGet("/access/{userId:guid}", async (Guid userId, string? permission, string? environment, string? application, string? project, string? resource,
            HttpContext http, RoleService s, CancellationToken ct) =>
            Results.Ok(await s.EffectiveAccessAsync(http.Actor(), userId, permission, new AccessScope(environment, application, project, resource), ct)));

        admin.MapGet("/policy", async (HttpContext http, AccessService access, IAuditLog audit, PolicyService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.SecurityManage, audit, ct);
            return Results.Ok(await s.ViewAsync(actor.TenantId, ct));
        });
        admin.MapGet("/policy/history", async (HttpContext http, AccessService access, IAuditLog audit, PolicyService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.SecurityManage, audit, ct);
            return Results.Ok(await s.HistoryAsync(actor.TenantId, ct));
        });
        admin.MapPut("/policy", async (PolicySaveRequest request, HttpContext http, AccessService access, IAuditLog audit, AuthService auth, PolicyService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.SecurityManage, audit, ct);
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.SaveAsync(actor, actor.TenantId, request.Settings, request.Reason, ct));
        });
        admin.MapPost("/policy/restore/{version:int}", async (int version, RestoreRequest request, HttpContext http, AccessService access, IAuditLog audit, AuthService auth, PolicyService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.SecurityManage, audit, ct);
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.RestoreAsync(actor, actor.TenantId, version, request.Reason, ct));
        });

        admin.MapGet("/applications", async (HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.ApplicationsAsync(http.Actor(), ct)));
        admin.MapPost("/applications", async (ApplicationInput input, HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.SaveApplicationAsync(http.Actor(), null, input, ct)));
        admin.MapPut("/applications/{id:guid}", async (Guid id, ApplicationInput input, HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.SaveApplicationAsync(http.Actor(), id, input, ct)));
        admin.MapGet("/catalog/products", async (HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.ProductsAsync(http.Actor(), ct)));
        admin.MapPost("/catalog/destinations/{key}/test", async (string key, HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.TestDestinationAsync(http.Actor(), key, ct)));

        admin.MapGet("/publications", async (HttpContext http, AccessService access, IAuditLog audit, PublicationService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.PublicationsManage, audit, ct);
            return Results.Ok(await s.ListForTenantAsync(actor.RequireTenant(), ct));
        });
        admin.MapPost("/publications/{id:guid}/retire", async (Guid id, HttpContext http, AccessService access, IAuditLog audit, PublicationService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.PublicationsManage, audit, ct);
            return Results.Ok(await s.RetireByAdminAsync(actor, id, ct));
        });
        admin.MapPost("/publications/{id:guid}/rollback", async (Guid id, RollbackRequest request, HttpContext http, AccessService access, IAuditLog audit, PublicationService s, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.PublicationsManage, audit, ct);
            return Results.Ok(await s.RollbackByAdminAsync(actor, id, request.Version, ct));
        });

        admin.MapGet("/identity-providers", async (HttpContext http, FederationService s, CancellationToken ct) => Results.Ok(await s.ListAsync(http.Actor(), ct)));
        admin.MapPost("/identity-providers", async (ProviderInput input, HttpContext http, AuthService auth, FederationService s, CancellationToken ct) =>
        {
            if (input.Enforced) await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.SaveAsync(http.Actor(), null, input, ct));
        });
        admin.MapPut("/identity-providers/{id:guid}", async (Guid id, ProviderInput input, HttpContext http, AuthService auth, FederationService s, CancellationToken ct) =>
        {
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.SaveAsync(http.Actor(), id, input, ct));
        });
        admin.MapPost("/identity-providers/{id:guid}/test", async (Guid id, HttpContext http, FederationService s, CancellationToken ct) => Results.Ok(await s.TestAsync(http.Actor(), id, ct)));
        admin.MapPost("/identity-providers/{id:guid}/activate", async (Guid id, ActivateRequest request, HttpContext http, AuthService auth, FederationService s, CancellationToken ct) =>
        {
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.ActivateAsync(http.Actor(), id, request.Enforce, ct));
        });
        admin.MapPost("/identity-providers/{id:guid}/disable", async (Guid id, HttpContext http, FederationService s, CancellationToken ct) => Results.Ok(await s.DisableAsync(http.Actor(), id, ct)));
        admin.MapPost("/identity-providers/{id:guid}/revert", async (Guid id, HttpContext http, AuthService auth, FederationService s, CancellationToken ct) =>
        {
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.RevertAsync(http.Actor(), id, ct));
        });

        admin.MapGet("/audit", async ([AsParameters] AuditQuery query, HttpContext http, AuditService s, CancellationToken ct) => Results.Ok(await s.QueryAsync(http.Actor(), false, query, ct)));
        admin.MapGet("/audit/export", async ([AsParameters] AuditQuery query, HttpContext http, AuditService s, CancellationToken ct) =>
            Results.File(System.Text.Encoding.UTF8.GetBytes(await s.ExportCsvAsync(http.Actor(), query, ct)), "text/csv; charset=utf-8", $"auditoria-{DateTime.UtcNow:yyyyMMddHHmm}.csv"));

        admin.MapGet("/integrations", async (HttpContext http, IWorkflowTasksAdapter workflow, AccessService access, IAuditLog audit, CancellationToken ct) =>
        {
            var actor = http.Actor();
            await access.EnsureAsync(actor.UserId, actor.RequireTenant(), Permissions.CatalogManage, audit, ct);
            return Results.Ok(new[]
            {
                new { product = "studio-workflow", status = workflow.IsSimulator ? "Simulador de desarrollo" : "Conectado por HTTP", pending = workflow.IsSimulator,
                      note = "Studio Workflow aún no existe. El portal usa el contrato de docs/integraciones.md." },
            });
        });
    }
}
