using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Services;

/// <summary>Tarea pendiente expuesta por Studio Workflow. <see cref="Revision"/> cambia con cada reasignación.</summary>
public sealed record WorkflowTask(string Id, string TenantKey, string Title, string ProcessName, string AssigneeSubject, string Status, int Revision,
    DateTimeOffset CreatedAt, DateTimeOffset? DueAt, string? OpenPath);

/// <summary>Contrato con Studio Workflow (aún no existe; ver docs/integraciones.md). Implementado por un simulador de desarrollo.</summary>
public interface IWorkflowTasksAdapter
{
    bool IsSimulator { get; }
    Task<IReadOnlyList<WorkflowTask>> PendingForAsync(string tenantKey, string subject, CancellationToken cancellationToken);
    Task<WorkflowTask?> GetAsync(string tenantKey, string taskId, CancellationToken cancellationToken);
    Task ApproveAsync(string tenantKey, string taskId, string subject, int expectedRevision, CancellationToken cancellationToken);
}

public sealed record TasksResult(string Status, IReadOnlyList<WorkflowTask> Items, string? Message, bool Simulated);

/// <summary>Bandeja de tareas. La caída de Workflow no afecta el resto del portal.</summary>
public sealed class WorkflowService(IWorkflowTasksAdapter adapter, AccessService access, IAuditLog audit)
{
    public async Task<TasksResult> MyTasksAsync(Actor actor, string tenantKey, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        if (!await access.HasAsync(actor.UserId, tenantId, Permissions.WorkflowApprove, cancellationToken))
            return new TasksResult("forbidden", [], "No tienes permiso para aprobar tareas.", adapter.IsSimulator);
        try
        {
            var items = await adapter.PendingForAsync(tenantKey, actor.UserId.ToString(), cancellationToken);
            return new TasksResult("ok", items, null, adapter.IsSimulator);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException or WorkflowUnavailableException)
        {
            return new TasksResult("unavailable", [], "Studio Workflow no está disponible en este momento. Las demás aplicaciones siguen funcionando.", adapter.IsSimulator);
        }
    }

    /// <summary>Antes de aprobar se vuelve a consultar la tarea: si fue reasignada o cambió de revisión, se rechaza.</summary>
    public async Task ApproveAsync(Actor actor, string tenantKey, string taskId, int revision, CancellationToken cancellationToken)
    {
        var tenantId = actor.RequireTenant();
        await access.EnsureAsync(actor.UserId, tenantId, Permissions.WorkflowApprove, audit, cancellationToken);
        WorkflowTask? task;
        try { task = await adapter.GetAsync(tenantKey, taskId, cancellationToken); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException or WorkflowUnavailableException)
        {
            throw new AppException(503, "WORKFLOW_UNAVAILABLE", "Studio Workflow no está disponible. Intenta más tarde.");
        }
        if (task is null || task.TenantKey != tenantKey) throw AppException.NotFound("La tarea no existe.");
        if (task.AssigneeSubject != actor.UserId.ToString() || task.Revision != revision || task.Status != "pending")
        {
            await audit.WriteAsync(new AuditRecord(AuditActions.AccessDenied, AuditOutcome.Denied, tenantId, actor.UserId, actor.Label, ResourceType: "workflow-task", ResourceId: taskId,
                Details: new Dictionary<string, object?> { ["reason"] = "Tarea reasignada o modificada" }), cancellationToken);
            throw AppException.Conflict("TASK_CHANGED", "La tarea fue reasignada o cambió. Actualiza tu bandeja antes de aprobar.");
        }
        await adapter.ApproveAsync(tenantKey, taskId, actor.UserId.ToString(), revision, cancellationToken);
        await audit.WriteAsync(new AuditRecord(AuditActions.TaskApproved, AuditOutcome.Success, tenantId, actor.UserId, actor.Label, ResourceType: "workflow-task", ResourceId: taskId), cancellationToken);
    }
}

public sealed class WorkflowUnavailableException(string message) : Exception(message);
