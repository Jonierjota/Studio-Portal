using Microsoft.EntityFrameworkCore;
using Studio.Portal.Application.Services;
using Studio.Portal.Infrastructure.Persistence;

namespace Studio.Portal.Api.Hosting;

/// <summary>Comandos de consola: migrate, bootstrap (token de instalación de un uso) y seed-demo (solo desarrollo).</summary>
public static class Commands
{
    public static async Task<int> RunAsync(WebApplication app, string command, string[] args)
    {
        switch (command)
        {
            case "migrate":
                await MigrateAndSeedAsync(app.Services);
                Console.WriteLine("Migraciones aplicadas y datos de referencia actualizados.");
                return 0;
            case "bootstrap":
            {
                await MigrateAndSeedAsync(app.Services);
                await using var scope = app.Services.CreateAsyncScope();
                var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
                var token = await auth.CreateBootstrapTokenAsync(CancellationToken.None);
                var origin = app.Configuration["Portal:PublicOrigin"] ?? "https://localhost:5443";
                // Se imprime en la consola del operador, nunca en el registro de la aplicación.
                Console.WriteLine("Token de instalación (un solo uso, vence en 24 horas):");
                Console.WriteLine($"{origin.TrimEnd('/')}/instalacion#token={token}");
                return 0;
            }
            case "seed-demo":
            {
                if (app.Environment.IsProduction())
                {
                    Console.Error.WriteLine("seed-demo no está permitido en producción.");
                    return 2;
                }
                await MigrateAndSeedAsync(app.Services);
                await using var scope = app.Services.CreateAsyncScope();
                var demo = scope.ServiceProvider.GetRequiredService<DemoSeeder>();
                var forms = Option(args, "--forms-origin") ?? "https://localhost:7101";
                var bi = Option(args, "--bi-origin") ?? "https://localhost:7102";
                var output = await demo.SeedAsync(forms, bi, CancellationToken.None);
                foreach (var line in output.Lines) Console.WriteLine(line);
                return 0;
            }
            default:
                Console.Error.WriteLine($"Comando desconocido: {command}. Use migrate, bootstrap o seed-demo.");
                return 1;
        }
    }

    public static async Task MigrateAndSeedAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        await db.Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<PortalSeeder>().SeedAsync(CancellationToken.None);
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
