using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Studio.Portal.Infrastructure.Persistence;

namespace Studio.Portal.IntegrationTests;

/// <summary>Workflow, auditoría, registros sin secretos e instalación.</summary>
[Collection(PortalCollection.Name)]
public sealed class OperationsTests(PortalFixture f)
{
    [Fact]
    public async Task Workflow_caido_no_bloquea_las_demas_aplicaciones()
    {
        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        Assert.Equal(HttpStatusCode.NoContent, (await ana.Client.PostAsJsonAsync("/api/dev/workflow/down", new { down = true })).StatusCode);
        try
        {
            var tasks = await ana.GetJsonAsync("/api/v1/home/tasks");
            Assert.Equal("unavailable", tasks.GetProperty("status").GetString());
            Assert.NotEmpty(await ana.AppsAsync());
        }
        finally
        {
            await ana.Client.PostAsJsonAsync("/api/dev/workflow/down", new { down = false });
        }
    }

    [Fact]
    public async Task Tarea_reasignada_exige_revalidar_antes_de_aprobar()
    {
        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        var created = await ana.Client.PostAsJsonAsync("/api/dev/workflow/tasks", new { title = "Aprobar vacaciones" });
        var task = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = task.GetProperty("id").GetString();
        var inbox = await ana.GetJsonAsync("/api/v1/home/tasks");
        Assert.Contains(inbox.GetProperty("items").EnumerateArray(), t => t.GetProperty("id").GetString() == id);

        await ana.Client.PostAsJsonAsync($"/api/dev/workflow/tasks/{id}/reassign", new { subject = Guid.NewGuid().ToString() });
        var approve = await ana.Client.PostAsJsonAsync($"/api/v1/home/tasks/{id}/approve", new { revision = 1 });
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);

        var second = await (await ana.Client.PostAsJsonAsync("/api/dev/workflow/tasks", new { title = "Otra" })).Content.ReadFromJsonAsync<JsonElement>();
        var ok = await ana.Client.PostAsJsonAsync($"/api/v1/home/tasks/{second.GetProperty("id").GetString()}/approve", new { revision = second.GetProperty("revision").GetInt32() });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
    }

    [Fact]
    public async Task Auditoria_encadenada_inmutable_y_registros_sin_secretos()
    {
        var platform = await f.PlatformAdminAsync();
        // Genera eventos con contraseña y tokens.
        var (client, _) = f.NewClient();
        await client.GetAsync("/api/v1/auth/csrf");
        await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "ana@demo.local", password = "Clave-secreta-que-no-debe-aparecer", tenantKey = (string?)null });
        var service = await f.ServiceTokenAsync();

        var verify = await platform.GetJsonAsync("/api/v1/platform/audit/verify");
        Assert.True(verify.GetProperty("valid").GetBoolean(), verify.ToString());

        var secrets = new[] { "Clave-secreta-que-no-debe-aparecer", PortalFixture.Password, service }.Concat(f.ClientSecrets.Values).ToList();
        var details = await f.Portal.DbAsync(db => db.AuditEvents.Select(x => x.DetailsJson).ToListAsync());
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(details, d => d != null && d.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(f.Portal.Logs.Lines, l => l.Contains(secret, StringComparison.Ordinal));
        }

        // La tabla de auditoría no admite modificaciones.
        await using var connection = new NpgsqlConnection(f.Portal.ConnectionString);
        await connection.OpenAsync();
        await using var update = new NpgsqlCommand("UPDATE portal.audit_events SET action = 'alterado'", connection);
        await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        await using var delete = new NpgsqlCommand("DELETE FROM portal.audit_events", connection);
        await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Exportacion_csv_es_solo_para_auditores_y_neutraliza_formulas()
    {
        var admin = await f.LoginAsync("admin-a@demo.local", tenant: "demo-a");
        // Separación de funciones: el administrador del tenant no exporta auditoría.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.GetAsync("/api/v1/admin/audit/export")).StatusCode);

        await f.CreateUserAsync("+formula@demo.local", ("demo-a", Studio.Portal.Domain.RoleTemplates.BusinessUser));
        await f.LoginAsync("+formula@demo.local", tenant: "demo-a");
        await f.CreateUserAsync("auditora@demo.local", ("demo-a", Studio.Portal.Domain.RoleTemplates.Auditor));
        var auditor = await f.LoginAsync("auditora@demo.local", tenant: "demo-a");
        var response = await auditor.Client.GetAsync("/api/v1/admin/audit/export");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var csv = await response.Content.ReadAsStringAsync();
        Assert.Contains("'+formula@demo.local", csv, StringComparison.Ordinal);
        Assert.DoesNotContain(",+formula", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Respuestas_incluyen_cabeceras_de_seguridad()
    {
        var response = await f.AnonymousClient().GetAsync("/health");
        Assert.True(response.Headers.Contains("Content-Security-Policy") || response.Content.Headers.Contains("Content-Security-Policy"));
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Las_migraciones_crean_el_esquema_portal()
    {
        var count = await f.Portal.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PortalDbContext>();
            return (await db.Database.GetAppliedMigrationsAsync()).Count();
        });
        Assert.True(count >= 2);
    }
}
