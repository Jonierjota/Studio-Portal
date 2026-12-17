using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Studio.Portal.Api.Endpoints;
using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Infrastructure;
using Studio.Portal.Infrastructure.Persistence;
using Studio.Portal.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);
var command = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "serve";

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRequestInfo, HttpRequestInfo>();
builder.Services.AddPortalCore(builder.Configuration, builder.Environment);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<AppearanceStore>();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Studio Portal API";
    document.Info.Version = "v1";
    document.Info.Description = "API del portal (sesión BFF) y API de publicaciones para productos (OAuth 2.0 client_credentials).";
    return Task.CompletedTask;
}));

builder.Services.AddAuthentication(PortalSessionHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, PortalSessionHandler>(PortalSessionHandler.SchemeName, null);
builder.Services.AddAuthorization(Policies.Configure);
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = CsrfMiddleware.HeaderName;
    options.Cookie.Name = "__Host-portal-af";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.HttpOnly = true;
});
builder.Services.AddPortalOpenIddict(builder.Configuration, builder.Environment);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("Portal:RateLimit:AuthPerMinute", 30), Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Solo se confía en proxies configurados explícitamente (Portal:KnownProxies).
    foreach (var proxy in builder.Configuration.GetSection("Portal:KnownProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
});
builder.Services.AddHsts(options => { options.MaxAge = TimeSpan.FromDays(365); options.IncludeSubDomains = true; });

var app = builder.Build();

if (command != "serve")
{
    Environment.ExitCode = await Commands.RunAsync(app, command, args);
    return;
}

if (app.Configuration.GetValue("Portal:AutoMigrate", app.Environment.IsDevelopment()))
{
    await Commands.MigrateAndSeedAsync(app.Services);
}

app.UseForwardedHeaders();
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        if (context.Context.Request.Path.StartsWithSegments("/themes"))
            context.Context.Response.Headers.CacheControl = "no-cache";
    }
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<CsrfMiddleware>();

app.MapOpenApi("/openapi/{documentName}.json");
app.MapGet("/health", async (PortalDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.Json(new { status = "degraded" }, statusCode: 503)).AllowAnonymous();
app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapHomeEndpoints();
app.MapAdminEndpoints();
app.MapPlatformEndpoints();
app.MapAppearanceEndpoints();
app.MapPublicationApi();
app.MapOidcEndpoints();
// Solo con el simulador de Workflow registrado (nunca en producción).
if ((app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
    && app.Services.GetService<Studio.Portal.Infrastructure.Integration.WorkflowSimulator>() is not null)
{
    app.MapDevEndpoints();
}
app.MapFallback(async context =>
{
    // SPA: rutas del cliente Angular. La API y OIDC nunca caen aquí.
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/connect"))
    {
        context.Response.StatusCode = 404;
        return;
    }
    var index = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html");
    if (!File.Exists(index))
    {
        context.Response.StatusCode = 404;
        await context.Response.WriteAsync("Compila el cliente: cd src/Studio.Portal.Web && npm run build");
        return;
    }
    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(index);
});

app.Run();

public partial class Program;
