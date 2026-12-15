using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Studio.Portal.SampleApp;

/// <summary>
/// Aplicación de referencia independiente: muestra cómo un producto (Forms, BI…) entra por SSO con el portal
/// (BFF con Authorization Code + PKCE) y cómo su API valida tokens del portal con su propia audiencia.
/// </summary>
public class SampleProgram
{
    public static void Main(string[] args) => Build(args).Run();

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        var authority = builder.Configuration["Portal:Authority"] ?? "https://localhost:5443";
        var audience = builder.Configuration["Api:Audience"] ?? throw new InvalidOperationException("Falta Api:Audience (p. ej. studio-forms-api).");
        var requiredPermission = builder.Configuration["Api:RequiredPermission"] ?? throw new InvalidOperationException("Falta Api:RequiredPermission.");
        var clientId = builder.Configuration["Oidc:ClientId"];
        var clientSecret = builder.Configuration["Oidc:ClientSecret"];
        var scope = builder.Configuration["Oidc:Scope"] ?? "forms.api";
        var appName = builder.Configuration["App:Name"] ?? "Aplicación de referencia";

        var auth = builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        });
        auth.AddJwtBearer(options =>
        {
            options.Authority = authority;
            options.Audience = audience;
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.FromSeconds(30), NameClaimType = "name",
                // Solo el algoritmo que emite el portal (ASVS V9.1.2).
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
            };
        });
        auth.AddCookie(options =>
        {
            options.Cookie.Name = "__Host-sample-" + audience;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.HttpOnly = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
        });
        auth.AddOpenIdConnect(options =>
        {
            options.Authority = authority;
            options.ClientId = clientId ?? "sin-configurar";
            options.ClientSecret = clientSecret;
            options.ResponseType = "code";
            options.UsePkce = true;
            options.SaveTokens = true;
            options.MapInboundClaims = false;
            options.GetClaimsFromUserInfoEndpoint = false;
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            options.Scope.Clear();
            foreach (var s in new[] { "openid", "profile", "email", "offline_access", scope }) options.Scope.Add(s);
            options.TokenValidationParameters.NameClaimType = "name";
        });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("api", p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser()
                .RequireClaim("tid").RequireClaim("perm", requiredPermission));
        });
        builder.Services.AddHttpClient("portal", c => c.BaseAddress = new Uri(authority.TrimEnd('/') + "/"));

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/health", () => Results.Ok(new { status = "ok", audience }));

        // ---- API protegida: valida firma, emisor, audiencia, vigencia, tenant y permiso, incluso por URL directa ----
        app.MapGet("/api/resource", (ClaimsPrincipal user) => Results.Ok(new
        {
            message = $"Recurso de {appName}",
            tenant = user.FindFirstValue("tid"),
            subject = user.FindFirstValue("sub"),
            permissions = user.FindAll("perm").Select(c => c.Value)
        })).RequireAuthorization("api");

        // Operación crítica: además del token, se comprueba en línea con introspección (revocación inmediata).
        app.MapPost("/api/critical", async (HttpContext http, IHttpClientFactory factory) =>
        {
            var token = http.Request.Headers.Authorization.ToString().Replace("Bearer ", "", StringComparison.Ordinal);
            var client = factory.CreateClient("portal");
            using var request = new HttpRequestMessage(HttpMethod.Post, "connect/introspect")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token, ["token_type_hint"] = "access_token" })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId ?? "")}:{Uri.EscapeDataString(clientSecret ?? "")}")));
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
            var active = body is not null && body.TryGetValue("active", out var a) && a.ToString() == "True";
            return active ? Results.Ok(new { message = "Operación crítica autorizada." }) : Results.Json(new { title = "Token revocado o inactivo." }, statusCode: 401);
        }).RequireAuthorization("api");

        // ---- Interfaz web (BFF): la sesión la mantiene el portal; aquí solo vive la cookie de esta aplicación ----
        app.MapGet("/", (HttpContext http) => Html(appName, http.User.Identity?.IsAuthenticated == true
            ? $"<p>Hola, {Enc(http.User.FindFirstValue("name"))}. Organización activa: <b>{Enc(http.User.FindFirstValue("tid"))}</b>.</p><p><a href='/llamar-api'>Llamar la API con mi token</a> · <a href='/salir'>Salir</a></p>"
            : "<p><a href='/entrar'>Entrar con Studio Portal</a></p>"));
        app.MapGet("/entrar", () => Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, [OpenIdConnectDefaults.AuthenticationScheme]));
        app.MapGet("/salir", () => Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]));
        app.MapGet("/llamar-api", async (HttpContext http) =>
        {
            var token = await http.GetTokenAsync("access_token");
            using var client = new HttpClient { BaseAddress = new Uri($"{http.Request.Scheme}://{http.Request.Host}/") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await client.GetAsync("api/resource");
            return Html(appName, $"<p>Respuesta de la API ({(int)response.StatusCode}):</p><pre>{Enc(await response.Content.ReadAsStringAsync())}</pre><p><a href='/'>Volver</a></p>");
        }).RequireAuthorization();
        app.MapGet("/{area:regex(^(forms|bi|designer)$)}/{**path}", (string area, string? path, HttpContext http) =>
            Html(appName, $"<p>Recurso <b>{Enc(area)}/{Enc(path)}</b> abierto por {Enc(http.User.FindFirstValue("name"))} en {Enc(http.User.FindFirstValue("tid"))}.</p><p>Permisos: {Enc(string.Join(", ", http.User.FindAll("perm").Select(c => c.Value)))}</p>"))
            .RequireAuthorization();
        return app;
    }

    private static string Enc(string? value) => HtmlEncoder.Default.Encode(value ?? "");

    private static IResult Html(string title, string body) => Results.Content(
        $"<!doctype html><html lang='es'><head><meta charset='utf-8'><title>{Enc(title)}</title><style>body{{font-family:Inter,system-ui,sans-serif;background:#F6F7F9;color:#222944;max-width:720px;margin:60px auto;padding:0 20px}}a{{color:#00569D;font-weight:700}}pre{{background:#151B2E;color:#e5f1fa;padding:14px;border-radius:10px;overflow:auto}}</style></head><body><h1>{Enc(title)}</h1>{body}</body></html>",
        "text/html; charset=utf-8");
}
