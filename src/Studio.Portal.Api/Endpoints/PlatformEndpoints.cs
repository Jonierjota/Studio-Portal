using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;

namespace Studio.Portal.Api.Endpoints;

public sealed record TenantStatusRequest(bool Active, string? Reason);
public sealed record TenantAdminRequest(string Email, string? DisplayName);
public sealed record SecurityStatusRequest(string Status);

/// <summary>Administración de plataforma: organizaciones, política base, catálogo y auditoría global.</summary>
public static class PlatformEndpoints
{
    public static void MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/v1/platform").WithTags("Plataforma").RequireAuthorization(Policies.Session);

        platform.MapGet("/tenants", async (HttpContext http, TenantService s, CancellationToken ct) => Results.Ok(await s.ListAsync(http.Actor(), ct)));
        platform.MapGet("/tenants/{id:guid}", async (Guid id, HttpContext http, TenantService s, CancellationToken ct) => Results.Ok(await s.GetAsync(http.Actor(), id, ct)));
        platform.MapPost("/tenants", async (TenantInput input, HttpContext http, TenantService s, CancellationToken ct) => Results.Ok(await s.CreateAsync(http.Actor(), input, ct)));
        platform.MapPut("/tenants/{id:guid}", async (Guid id, TenantInput input, HttpContext http, TenantService s, CancellationToken ct) => Results.Ok(await s.UpdateAsync(http.Actor(), id, input, ct)));
        platform.MapPost("/tenants/{id:guid}/status", async (Guid id, TenantStatusRequest request, HttpContext http, AuthService auth, TenantService s, CancellationToken ct) =>
        {
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.SetStatusAsync(http.Actor(), id, request.Active, request.Reason, ct));
        });
        platform.MapPost("/tenants/{id:guid}/domains/{domain}/verify", async (Guid id, string domain, HttpContext http, TenantService s, CancellationToken ct) =>
        {
            await s.VerifyDomainAsync(http.Actor(), id, domain, ct);
            return Results.NoContent();
        });
        platform.MapPost("/tenants/{id:guid}/admins", async (Guid id, TenantAdminRequest request, HttpContext http, MembershipService s, CancellationToken ct) =>
            Results.Ok(await s.InviteTenantAdminAsync(http.Actor(), id, request.Email, request.DisplayName, ct)));

        platform.MapGet("/policy", async (HttpContext http, AccessService access, IAuditLog audit, PolicyService s, CancellationToken ct) =>
        {
            await access.EnsurePlatformAsync(http.Actor().UserId, Permissions.PlatformSecurityManage, audit, ct);
            return Results.Ok(await s.ViewAsync(null, ct));
        });
        platform.MapGet("/policy/history", async (HttpContext http, AccessService access, IAuditLog audit, PolicyService s, CancellationToken ct) =>
        {
            await access.EnsurePlatformAsync(http.Actor().UserId, Permissions.PlatformSecurityManage, audit, ct);
            return Results.Ok(await s.HistoryAsync(null, ct));
        });
        platform.MapPut("/policy", async (PolicySaveRequest request, HttpContext http, AccessService access, IAuditLog audit, AuthService auth, PolicyService s, CancellationToken ct) =>
        {
            await access.EnsurePlatformAsync(http.Actor().UserId, Permissions.PlatformSecurityManage, audit, ct);
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.SaveAsync(http.Actor(), null, request.Settings, request.Reason, ct));
        });
        platform.MapPost("/policy/restore/{version:int}", async (int version, RestoreRequest request, HttpContext http, AccessService access, IAuditLog audit, AuthService auth, PolicyService s, CancellationToken ct) =>
        {
            await access.EnsurePlatformAsync(http.Actor().UserId, Permissions.PlatformSecurityManage, audit, ct);
            await auth.EnsureRecentAuthenticationAsync(http.Session(), ct);
            return Results.Ok(await s.RestoreAsync(http.Actor(), null, version, request.Reason, ct));
        });

        platform.MapGet("/catalog/products", async (HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.ProductsAsync(http.Actor(), ct)));
        platform.MapPut("/catalog/products/{key}/security", async (string key, SecurityStatusRequest request, HttpContext http, CatalogService s, CancellationToken ct) =>
        {
            if (!Enum.TryParse<ProductSecurityStatus>(request.Status, true, out var status)) throw AppException.Validation("Estado no válido.");
            await s.SetProductSecurityAsync(http.Actor(), key, status, ct);
            return Results.NoContent();
        });
        platform.MapPost("/catalog/destinations", async (DestinationInput input, HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.SaveDestinationAsync(http.Actor(), input, ct)));
        platform.MapPost("/catalog/destinations/{key}/test", async (string key, HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.TestDestinationAsync(http.Actor(), key, ct)));
        platform.MapPost("/catalog/tools", async (ToolDto input, HttpContext http, CatalogService s, CancellationToken ct) => Results.Ok(await s.SaveToolAsync(http.Actor(), input, ct)));

        platform.MapGet("/audit", async ([AsParameters] AuditQuery query, HttpContext http, AuditService s, CancellationToken ct) => Results.Ok(await s.QueryAsync(http.Actor(), true, query, ct)));
        platform.MapGet("/audit/verify", async (HttpContext http, AuditService s, CancellationToken ct) => Results.Ok(await s.VerifyChainAsync(http.Actor(), ct)));
    }
}
