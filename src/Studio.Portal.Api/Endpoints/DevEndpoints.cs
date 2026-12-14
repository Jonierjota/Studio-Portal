using Studio.Portal.Api.Hosting;
using Studio.Portal.Infrastructure.Integration;

namespace Studio.Portal.Api.Endpoints;

public sealed record DevTaskRequest(string? Title);
public sealed record DevDownRequest(bool Down);
public sealed record DevReassignRequest(string Subject);

/// <summary>Solo en desarrollo: controla el simulador de Studio Workflow.</summary>
public static class DevEndpoints
{
    public static void MapDevEndpoints(this IEndpointRouteBuilder app)
    {
        var dev = app.MapGroup("/api/dev/workflow").WithTags("Desarrollo").RequireAuthorization(Policies.Session).ExcludeFromDescription();
        dev.MapPost("/tasks", (DevTaskRequest request, HttpContext http, WorkflowSimulator simulator) =>
        {
            var s = http.Session();
            if (s.ActiveTenant is null) return Results.BadRequest();
            return Results.Ok(simulator.Add(s.ActiveTenant.Key, request.Title ?? "Aprobar solicitud de vacaciones", "Vacaciones", s.User.Id.ToString()));
        });
        dev.MapPost("/down", (DevDownRequest request, WorkflowSimulator simulator) => { simulator.Down = request.Down; return Results.NoContent(); });
        dev.MapPost("/tasks/{id}/reassign", (string id, DevReassignRequest request, WorkflowSimulator simulator) => Results.Ok(simulator.Reassign(id, request.Subject)));
    }
}
