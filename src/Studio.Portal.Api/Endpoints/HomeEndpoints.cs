using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Services;

namespace Studio.Portal.Api.Endpoints;

public sealed record ApproveRequest(int Revision);

public static class HomeEndpoints
{
    public static void MapHomeEndpoints(this IEndpointRouteBuilder app)
    {
        var home = app.MapGroup("/api/v1/home").WithTags("Inicio").RequireAuthorization(Policies.Session);

        home.MapGet("/apps", async (string? q, HttpContext http, HomeService service, CancellationToken ct) =>
            Results.Ok(await service.MyApplicationsAsync(http.Actor(), q, ct)));

        home.MapPost("/apps/{id:guid}/launch", async (Guid id, HttpContext http, HomeService service, CancellationToken ct) =>
            Results.Ok(await service.LaunchAsync(http.Actor(), id, ct)));

        home.MapPut("/apps/{id:guid}/favorite", async (Guid id, HttpContext http, HomeService service, CancellationToken ct) =>
        {
            await service.SetFavoriteAsync(http.Actor(), id, true, ct);
            return Results.NoContent();
        });

        home.MapDelete("/apps/{id:guid}/favorite", async (Guid id, HttpContext http, HomeService service, CancellationToken ct) =>
        {
            await service.SetFavoriteAsync(http.Actor(), id, false, ct);
            return Results.NoContent();
        });

        home.MapGet("/tools", async (HttpContext http, HomeService service, CancellationToken ct) =>
            Results.Ok(await service.ToolsAsync(http.Actor(), ct)));

        home.MapGet("/tasks", async (HttpContext http, WorkflowService service, CancellationToken ct) =>
            Results.Ok(await service.MyTasksAsync(http.Actor(), http.Session().ActiveTenant?.Key ?? "", ct)));

        home.MapPost("/tasks/{id}/approve", async (string id, ApproveRequest request, HttpContext http, WorkflowService service, CancellationToken ct) =>
        {
            await service.ApproveAsync(http.Actor(), http.Session().ActiveTenant?.Key ?? "", id, request.Revision, ct);
            return Results.NoContent();
        });
    }
}
