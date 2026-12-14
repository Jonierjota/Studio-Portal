using System.Collections.Concurrent;
using System.Net.Http.Json;
using Studio.Portal.Application.Services;

namespace Studio.Portal.Infrastructure.Integration;

/// <summary>
/// Simulador EXCLUSIVO de desarrollo y pruebas del contrato de Studio Workflow (que aún no existe).
/// Nunca se registra en producción (ver ServiceCollectionExtensions).
/// </summary>
public sealed class WorkflowSimulator(TimeProvider time) : IWorkflowTasksAdapter
{
    private readonly ConcurrentDictionary<string, WorkflowTask> tasks = new();

    public bool IsSimulator => true;
    public bool Down { get; set; }

    public WorkflowTask Add(string tenantKey, string title, string process, string assigneeSubject, string? openPath = null)
    {
        var task = new WorkflowTask("t-" + Guid.NewGuid().ToString("N")[..10], tenantKey, title, process, assigneeSubject, "pending", 1, time.GetUtcNow(), time.GetUtcNow().AddDays(2), openPath);
        tasks[task.Id] = task;
        return task;
    }

    public WorkflowTask Reassign(string taskId, string newAssignee)
    {
        var task = tasks[taskId] with { };
        task = task with { AssigneeSubject = newAssignee, Revision = task.Revision + 1 };
        tasks[taskId] = task;
        return task;
    }

    public Task<IReadOnlyList<WorkflowTask>> PendingForAsync(string tenantKey, string subject, CancellationToken cancellationToken)
    {
        Ensure();
        IReadOnlyList<WorkflowTask> list = tasks.Values.Where(t => t.TenantKey == tenantKey && t.AssigneeSubject == subject && t.Status == "pending").OrderBy(t => t.CreatedAt).ToList();
        return Task.FromResult(list);
    }

    public Task<WorkflowTask?> GetAsync(string tenantKey, string taskId, CancellationToken cancellationToken)
    {
        Ensure();
        return Task.FromResult(tasks.TryGetValue(taskId, out var t) && t.TenantKey == tenantKey ? t : null);
    }

    public Task ApproveAsync(string tenantKey, string taskId, string subject, int expectedRevision, CancellationToken cancellationToken)
    {
        Ensure();
        // El dueño de los datos (Workflow) vuelve a validar responsable y revisión.
        var task = tasks[taskId];
        if (task.TenantKey != tenantKey || task.AssigneeSubject != subject || task.Revision != expectedRevision) throw new InvalidOperationException("Revisión desactualizada.");
        tasks[taskId] = task with { Status = "approved", Revision = task.Revision + 1 };
        return Task.CompletedTask;
    }

    private void Ensure()
    {
        if (Down) throw new WorkflowUnavailableException("Simulador configurado como caído.");
    }
}

/// <summary>Adaptador HTTP para cuando exista Studio Workflow (contrato en docs/integraciones.md).</summary>
public sealed class HttpWorkflowAdapter(HttpClient http) : IWorkflowTasksAdapter
{
    public bool IsSimulator => false;

    public async Task<IReadOnlyList<WorkflowTask>> PendingForAsync(string tenantKey, string subject, CancellationToken cancellationToken) =>
        await http.GetFromJsonAsync<List<WorkflowTask>>($"api/v1/tenants/{Uri.EscapeDataString(tenantKey)}/tasks?assignee={Uri.EscapeDataString(subject)}&status=pending", cancellationToken) ?? [];

    public async Task<WorkflowTask?> GetAsync(string tenantKey, string taskId, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"api/v1/tenants/{Uri.EscapeDataString(tenantKey)}/tasks/{Uri.EscapeDataString(taskId)}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowTask>(cancellationToken);
    }

    public async Task ApproveAsync(string tenantKey, string taskId, string subject, int expectedRevision, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync($"api/v1/tenants/{Uri.EscapeDataString(tenantKey)}/tasks/{Uri.EscapeDataString(taskId)}/approve",
            new { subject, expectedRevision }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
