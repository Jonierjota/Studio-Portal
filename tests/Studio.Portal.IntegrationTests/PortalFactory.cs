using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Persistence;

namespace Studio.Portal.IntegrationTests;

/// <summary>
/// Portal real (TestServer) contra PostgreSQL real: cada fábrica crea su propia base y la elimina al terminar.
/// Conexión: variable PORTAL_TEST_CONNECTION (sin base) o, por defecto, postgres local.
/// </summary>
public sealed class PortalFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string database = "studio_portal_test_" + Guid.NewGuid().ToString("N")[..12];
    private readonly string keyDirectory = Path.Combine(Path.GetTempPath(), "studio-portal-keys-" + Guid.NewGuid().ToString("N"));
    public CapturingEmailSender Emails { get; } = new();
    public InMemoryLoggerProvider Logs { get; } = new();
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);
    public FakeExternalOidcClient ExternalIdp { get; } = new();

    public static string BaseConnection =>
        Environment.GetEnvironmentVariable("PORTAL_TEST_CONNECTION")
        ?? $"Host=localhost;Username=postgres;Password={Environment.GetEnvironmentVariable("PGPASSWORD") ?? ReadLocalPassword()}";

    public string ConnectionString => new NpgsqlConnectionStringBuilder(BaseConnection) { Database = database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting (y no ConfigureAppConfiguration): Program lee la configuración al registrar servicios.
        builder.UseSetting("ConnectionStrings:Portal", ConnectionString);
        builder.UseSetting("Portal:PublicOrigin", "https://localhost");
        builder.UseSetting("Portal:AutoMigrate", "true");
        builder.UseSetting("Portal:AllowInsecureLocalDestinations", "true");
        builder.UseSetting("Portal:Home:Environment", "test");
        builder.UseSetting("Portal:Auth:ProgressiveDelay", "false");
        builder.UseSetting("Portal:Workflow:Mode", "Simulator");
        builder.UseSetting("Portal:RateLimit:AuthPerMinute", "10000");
        builder.UseSetting("Portal:Oidc:DevelopmentKeyDirectory", keyDirectory);
        builder.UseSetting("Portal:AppearanceDirectory", Path.Combine(keyDirectory, "appearance"));
        builder.UseSetting("Portal:Email:Mode", "Pickup");
        builder.UseSetting("Portal:BreachedPasswords:UsePwnedPasswords", "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddLogging(logging => logging.AddProvider(Logs));
            services.RemoveAll<IExternalOidcClient>();
            services.AddSingleton<IExternalOidcClient>(ExternalIdp);
        });
    }

    public HttpClient CreatePortalClient() =>
        CreateDefaultClient(new Uri("https://localhost"), new CookieAndCsrfHandler());

    public async Task InitializeAsync()
    {
        // Fuerza el arranque (migraciones y datos de referencia).
        _ = Server;
        await Task.CompletedTask;
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(BaseConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
        try { Directory.Delete(keyDirectory, true); } catch (IOException) { }
    }

    public async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public Task WithScopeAsync(Func<IServiceProvider, Task> action) => WithScopeAsync<object?>(async sp => { await action(sp); return null; });

    public Task<T> DbAsync<T>(Func<PortalDbContext, Task<T>> action) => WithScopeAsync(sp => action(sp.GetRequiredService<PortalDbContext>()));

    private static string ReadLocalPassword()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pgpw");
        return File.Exists(file) ? File.ReadAllText(file).Trim() : "postgres";
    }
}

/// <summary>Guarda cookies (incluidas las Secure en https://localhost) y agrega la cabecera CSRF en peticiones mutantes.</summary>
public sealed class CookieAndCsrfHandler : DelegatingHandler
{
    public CookieContainer Cookies { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var header = Cookies.GetCookieHeader(uri);
        if (!string.IsNullOrEmpty(header)) request.Headers.Add("Cookie", header);
        if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head && !request.Headers.Contains("X-XSRF-TOKEN"))
        {
            var xsrf = Cookies.GetCookies(uri)["XSRF-TOKEN"]?.Value;
            if (xsrf is not null) request.Headers.Add("X-XSRF-TOKEN", xsrf);
        }
        var response = await base.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
            foreach (var value in values) Cookies.SetCookies(uri, value);
        return response;
    }
}

public sealed class CapturingEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public string LastLinkToken(string to, string marker)
    {
        var message = Sent.Reverse().First(m => m.To == to && m.Body.Contains(marker, StringComparison.Ordinal));
        var index = message.Body.IndexOf("#token=", StringComparison.Ordinal) + "#token=".Length;
        return new string(message.Body[index..].TakeWhile(c => !char.IsWhiteSpace(c)).ToArray());
    }
}

public sealed class InMemoryLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }

    private sealed class Logger(InMemoryLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Lines.Enqueue($"{category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>Proveedor externo simulado: devuelve las declaraciones que la prueba configure.</summary>
public sealed class FakeExternalOidcClient : IExternalOidcClient
{
    public ExternalClaims? NextClaims { get; set; }

    public Task<Uri> BuildAuthorizeUrlAsync(IdentityProviderConfig provider, string clientSecret, string redirectUri, string state, string nonce, string codeChallenge, CancellationToken cancellationToken) =>
        Task.FromResult(new Uri($"https://idp.test/authorize?state={Uri.EscapeDataString(state)}"));

    public Task<ExternalClaims> RedeemAsync(IdentityProviderConfig provider, string? clientSecret, string redirectUri, string code, string codeVerifier, string nonce, CancellationToken cancellationToken) =>
        Task.FromResult(NextClaims ?? throw new InvalidOperationException("Configure NextClaims."));

    public Task<string> TestAsync(IdentityProviderConfig provider, CancellationToken cancellationToken) => Task.FromResult("ok");
}
