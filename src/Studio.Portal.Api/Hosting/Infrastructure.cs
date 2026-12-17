using System.Diagnostics;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Studio.Portal.Application.Abstractions;

namespace Studio.Portal.Api.Hosting;

public sealed class HttpRequestInfo(IHttpContextAccessor accessor) : IRequestInfo
{
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();
    public string? CorrelationId => Activity.Current?.TraceId.ToString() ?? accessor.HttpContext?.TraceIdentifier;
}

/// <summary>Traduce errores a ProblemDetails sin filtrar detalles internos.</summary>
public sealed class AppExceptionHandler(ILogger<AppExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is AppException app)
        {
            context.Response.StatusCode = app.Status;
            await context.Response.WriteAsJsonAsync(new { type = "about:blank", title = app.Message, status = app.Status, code = app.Code, errors = app.Errors,
                traceId = Activity.Current?.TraceId.ToString() }, cancellationToken);
            return true;
        }
        if (exception is BadHttpRequestException bad)
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsJsonAsync(new { type = "about:blank", title = "La solicitud no es válida.", status = 400, code = "BAD_REQUEST" }, cancellationToken);
            logger.LogInformation("Solicitud inválida: {Message}", bad.Message);
            return true;
        }
        logger.LogError(exception, "Error no controlado.");
        context.Response.StatusCode = 500;
        await context.Response.WriteAsJsonAsync(new { type = "about:blank", title = "Ocurrió un error inesperado.", status = 500, code = "INTERNAL", traceId = Activity.Current?.TraceId.ToString() }, cancellationToken);
        return true;
    }
}

/// <summary>Cabeceras de seguridad comunes (CSP estricta, sin marcos, sin sniffing) y no-store para la API.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, IWebHostEnvironment environment, AppearanceStore appearance)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        var path = context.Request.Path;
        var externalSources = "";
        if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/connect") &&
            (Path.GetExtension(path.Value) is "" or ".html" or null) &&
            !string.Equals(context.Request.Query["tema"], "base", StringComparison.Ordinal))
        {
            var styles = await appearance.ReadAsync(context.RequestAborted);
            var origins = styles.Files.Where(file => file.Url is not null)
                .Select(file => new Uri(file.Url!).GetLeftPart(UriPartial.Authority))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            externalSources = string.Concat(origins.Select(origin => " " + origin));
        }
        headers["Content-Security-Policy"] =
            $"default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'{externalSources}; img-src 'self' data:; font-src 'self'{externalSources}; connect-src 'self'; " +
            "frame-ancestors 'none'; base-uri 'self'; form-action 'self' https:; object-src 'none'" + (environment.IsDevelopment() ? "" : "; upgrade-insecure-requests");
        if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/connect"))
        {
            headers.CacheControl = "no-store";
            headers.Pragma = "no-cache";
        }
        await next(context);
    }
}

/// <summary>Protección CSRF: toda petición mutante a la API de la sesión exige el token antifalsificación en cabecera.</summary>
public sealed class CsrfMiddleware(RequestDelegate next, IAntiforgery antiforgery)
{
    public const string HeaderName = "X-XSRF-TOKEN";
    public const string CookieName = "XSRF-TOKEN";

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var unsafeMethod = !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) || HttpMethods.IsOptions(context.Request.Method));
        // La API de publicaciones usa tokens Bearer (sin cookies), por eso no requiere token CSRF.
        if (unsafeMethod && path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/v1/publications") && !path.StartsWithSegments("/api/v1/auth/external/callback"))
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { type = "about:blank", title = "Token CSRF ausente o no válido. Recarga la página.", status = 400, code = "CSRF" });
                return;
            }
        }
        await next(context);
    }

    public static void Issue(HttpContext context, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append(CookieName, tokens.RequestToken!, new CookieOptions { HttpOnly = false, Secure = true, SameSite = SameSiteMode.Strict, Path = "/" });
    }
}
