using System.Text;
using Studio.Portal.Api.Hosting;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;

namespace Studio.Portal.Api.Endpoints;

public sealed record AppearanceUrlsRequest(string[]? Urls);

public static class AppearanceEndpoints
{
    private const string PublicPath = "/api/v1/appearance";
    private const string CssContentType = "text/css; charset=utf-8";

    public static void MapAppearanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet($"{PublicPath}/portal.css", async (AppearanceStore store, CancellationToken ct) =>
        {
            var state = await store.ReadAsync(ct);
            var imports = state.Files.Where(file => file.Enabled)
                .Select(file => $"@import url(\"{file.Url ?? $"{PublicPath}/{file.Id:D}.css"}\");");
            return Results.Text(string.Join('\n', imports), CssContentType);
        }).AllowAnonymous();

        app.MapGet($"{PublicPath}/{{id:guid}}.css", async (Guid id, AppearanceStore store, CancellationToken ct) =>
        {
            var state = await store.ReadAsync(ct);
            var file = Array.Find(state.Files, file => file.Enabled && file.Id == id && file.Url is null);
            return file is null ? Results.NotFound() : Results.Text(file.Css, CssContentType);
        }).AllowAnonymous();

        var admin = app.MapGroup("/api/v1/platform/appearance").WithTags("Apariencia").RequireAuthorization(Policies.Session);
        admin.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var access = http.RequestServices.GetRequiredService<AccessService>();
            var audit = http.RequestServices.GetRequiredService<IAuditLog>();
            await access.EnsurePlatformAsync(http.Actor().UserId, Permissions.PlatformCatalogManage, audit, http.RequestAborted);
            return await next(context);
        });

        admin.MapGet("/", async (AppearanceStore store, CancellationToken ct) => Metadata(await store.ReadAsync(ct)));
        admin.MapPost("/", async (HttpContext http, AppearanceStore store, IAuditLog audit, CancellationToken ct) =>
        {
            var request = http.Request;
            if (!request.HasFormContentType)
                throw AppException.Validation("Selecciona uno o varios archivos .css.");
            var form = await request.ReadFormAsync(ct);
            if (form.Files.Count is 0 or > AppearanceStore.MaxFiles)
                throw AppException.Validation($"Selecciona entre 1 y {AppearanceStore.MaxFiles} archivos .css.");

            var files = new List<AppearanceFile>(form.Files.Count);
            foreach (var upload in form.Files)
                files.Add(await ReadCssAsync(upload, ct));

            var result = await store.AddAsync([.. files], ct);
            await RecordChangeAsync(http, audit, "upload", null, ct);
            return Metadata(result);
        });
        admin.MapPost("/urls", async (AppearanceUrlsRequest request, HttpContext http, AppearanceStore store, IAuditLog audit, CancellationToken ct) =>
        {
            if (request.Urls is not { Length: > 0 and <= AppearanceStore.MaxFiles })
                throw AppException.Validation($"Ingresa entre 1 y {AppearanceStore.MaxFiles} URL HTTPS.");

            var result = await store.AddAsync(request.Urls.Select(AppearanceStore.FromUrl).ToArray(), ct);
            await RecordChangeAsync(http, audit, "add-url", null, ct);
            return Metadata(result);
        });
        admin.MapPut("/{id:guid}", async (Guid id, AppearanceFileUpdate update, HttpContext http, AppearanceStore store, IAuditLog audit, CancellationToken ct) =>
        {
            var result = await store.UpdateAsync(id, update, ct);
            await RecordChangeAsync(http, audit, "update", id, ct);
            return Metadata(result);
        });
        admin.MapDelete("/{id:guid}", async (Guid id, HttpContext http, AppearanceStore store, IAuditLog audit, CancellationToken ct) =>
        {
            var result = await store.RemoveAsync(id, ct);
            await RecordChangeAsync(http, audit, "delete", id, ct);
            return Metadata(result);
        });
    }

    private static IResult Metadata(AppearanceSnapshot state) =>
        Results.Ok(state.Files.Select(file => new { file.Id, file.Name, file.Enabled, file.Url }));

    private static async Task<AppearanceFile> ReadCssAsync(IFormFile upload, CancellationToken ct)
    {
        var name = Path.GetFileName(upload.FileName.Replace('\\', '/'));
        if (name.Length > 150 || name.Any(char.IsControl) || !string.Equals(Path.GetExtension(name), ".css", StringComparison.OrdinalIgnoreCase))
            throw AppException.Validation("Solo se admiten archivos con extensión .css y un nombre válido.");
        if (upload.Length is <= 0 or > AppearanceStore.MaxFileBytes)
            throw AppException.Validation("Cada hoja debe tener contenido y ocupar hasta 256 KB.");

        await using var stream = upload.OpenReadStream();
        var data = new byte[(int)upload.Length];
        await stream.ReadExactlyAsync(data, ct);
        string css;
        try { css = new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw AppException.Validation("Guarda el archivo CSS con codificación UTF-8."); }
        if (string.IsNullOrWhiteSpace(css) || css.Contains('\0'))
            throw AppException.Validation("La hoja de estilo debe contener texto CSS.");

        return new AppearanceFile(Guid.NewGuid(), name, css, true);
    }

    private static async Task RecordChangeAsync(HttpContext http, IAuditLog audit, string operation, Guid? id, CancellationToken ct)
    {
        var actor = http.Actor();
        await audit.WriteAsync(new AuditRecord(AuditActions.AppearanceChanged, AuditOutcome.Success, null, actor.UserId, actor.Label,
            ResourceType: "stylesheet", ResourceId: id?.ToString(), Details: new Dictionary<string, object?> { ["operation"] = operation }), ct);
    }
}
