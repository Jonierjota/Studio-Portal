using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Security;
using Studio.Portal.Application.Services;
using Studio.Portal.Infrastructure.Integration;
using Studio.Portal.Infrastructure.Persistence;
using Studio.Portal.Infrastructure.Security;

namespace Studio.Portal.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Registra persistencia, servicios de aplicación y adaptadores. El host agrega OpenIddict y la API.</summary>
    public static IServiceCollection AddPortalCore(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("Portal")
            ?? throw new InvalidOperationException("Falta ConnectionStrings:Portal (use variables de entorno o user-secrets; nunca el repositorio).");
        services.AddDbContext<PortalDbContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PortalDbContext.Schema))
                   .UseSnakeCaseNamingConvention();
            options.UseOpenIddict();
        });
        services.AddScoped<IPortalDb>(sp => sp.GetRequiredService<PortalDbContext>());

        services.AddDataProtection().SetApplicationName("Studio.Portal").PersistKeysToDbContext<PortalDbContext>();

        services.Configure<PortalOptions>(configuration.GetSection("Portal"));
        services.Configure<AuthOptions>(configuration.GetSection("Portal:Auth"));
        services.Configure<HomeOptions>(configuration.GetSection("Portal:Home"));
        services.Configure<EmailOptions>(configuration.GetSection("Portal:Email"));
        services.Configure<OidcOptions>(configuration.GetSection("Portal:Oidc"));
        services.TryAddSingletonTimeProvider();
        services.AddMemoryCache();

        services.AddSingleton<PasswordHashing>();
        services.AddScoped<PasswordPolicy>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<ISecretProtector, DataProtectionSecretProtector>();
        services.AddScoped<ITokenRevoker, OpenIddictTokenRevoker>();
        services.AddScoped<AccessService>();
        services.AddScoped<PolicyService>();
        services.AddScoped<ThrottleService>();
        services.AddScoped<SessionService>();
        services.AddScoped<AuthService>();
        services.AddScoped<TenantService>();
        services.AddScoped<MembershipService>();
        services.AddScoped<RoleService>();
        services.AddScoped<CatalogService>();
        services.AddScoped<PublicationService>();
        services.AddScoped<HomeService>();
        services.AddScoped<AuditService>();
        services.AddScoped<FederationService>();
        services.AddScoped<WorkflowService>();
        services.AddScoped<PortalSeeder>();
        services.AddScoped<DemoSeeder>();

        var email = configuration.GetSection("Portal:Email").Get<EmailOptions>() ?? new EmailOptions();
        if (email.Mode.Equals("Smtp", StringComparison.OrdinalIgnoreCase)) services.AddScoped<IEmailSender, SmtpEmailSender>();
        else services.AddScoped<IEmailSender, PickupEmailSender>();

        var portal = configuration.GetSection("Portal").Get<PortalOptions>() ?? new PortalOptions();
        services.AddHttpClient(HttpDestinationProbe.ClientName, c => c.Timeout = TimeSpan.FromSeconds(5))
            .ConfigurePrimaryHttpMessageHandler(() => HttpDestinationProbe.CreateHandler(portal.AllowInsecureLocalDestinations));
        services.AddScoped<IDestinationProbe, HttpDestinationProbe>();
        services.AddHttpClient(ExternalOidcClient.ClientName, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddScoped<IExternalOidcClient, ExternalOidcClient>();

        if (configuration.GetValue("Portal:BreachedPasswords:UsePwnedPasswords", false))
        {
            services.AddHttpClient(PwnedPasswordsChecker.ClientName, c => { c.BaseAddress = new Uri("https://api.pwnedpasswords.com/"); c.Timeout = TimeSpan.FromSeconds(3); c.DefaultRequestHeaders.Add("Add-Padding", "true"); });
            services.AddScoped<IBreachedPasswordChecker, PwnedPasswordsChecker>();
        }
        else services.AddScoped<IBreachedPasswordChecker, NoExternalBreachChecker>();

        var workflowMode = configuration.GetValue("Portal:Workflow:Mode", environment.IsProduction() ? "Http" : "Simulator");
        if (workflowMode == "Simulator")
        {
            if (environment.IsProduction()) throw new InvalidOperationException("El simulador de Workflow no puede usarse en producción.");
            services.AddSingleton<WorkflowSimulator>();
            services.AddSingleton<IWorkflowTasksAdapter>(sp => sp.GetRequiredService<WorkflowSimulator>());
        }
        else
        {
            var baseUrl = configuration["Portal:Workflow:BaseUrl"];
            services.AddHttpClient<IWorkflowTasksAdapter, HttpWorkflowAdapter>(c =>
            {
                c.BaseAddress = new Uri(string.IsNullOrEmpty(baseUrl) ? "https://workflow.invalid/" : baseUrl.TrimEnd('/') + "/");
                c.Timeout = TimeSpan.FromSeconds(4);
            });
        }
        return services;
    }

    private static void TryAddSingletonTimeProvider(this IServiceCollection services)
    {
        if (services.All(d => d.ServiceType != typeof(TimeProvider))) services.AddSingleton(TimeProvider.System);
    }
}
