using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Validation.AspNetCore;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Application.Services;

namespace Studio.Portal.Api.Endpoints;

/// <summary>
/// API v1 de publicaciones para productos (client_credentials, alcance portal.publications).
/// El producto del llamador sale de la vinculación del cliente en la base, nunca del cuerpo de la petición.
/// </summary>
public static class PublicationApiEndpoints
{
    public static void MapPublicationApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/publications").WithTags("Publicaciones (productos)")
            .RequireAuthorization(Hosting.Policies.Publisher);

        api.MapPost("", async (PublicationRegistration input, HttpContext http, IPortalDb db, PublicationService s, CancellationToken ct) =>
        {
            var result = await s.RegisterAsync(await CallerAsync(http, db, ct), input, ct);
            return result.Created ? Results.Created($"/api/v1/publications/{input.TenantKey}/{input.Environment}/{input.ProductKey}/{input.ResourceKey}", result.Publication) : Results.Ok(result.Publication);
        }).WithSummary("Registra (idempotente) una versión de un recurso publicado.");

        api.MapGet("", async (string tenantKey, HttpContext http, IPortalDb db, PublicationService s, CancellationToken ct) =>
            Results.Ok(await s.ListForProductAsync(await CallerAsync(http, db, ct), tenantKey, ct))).WithSummary("Lista las publicaciones del producto en un tenant.");

        api.MapGet("/{tenantKey}/{environment}/{productKey}/{resourceKey}", async (string tenantKey, string environment, string productKey, string resourceKey, HttpContext http, IPortalDb db, PublicationService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(await CallerAsync(http, db, ct), tenantKey, environment, productKey, resourceKey, ct))).WithSummary("Consulta una publicación.");

        api.MapPost("/{tenantKey}/{environment}/{productKey}/{resourceKey}/retire", async (string tenantKey, string environment, string productKey, string resourceKey, HttpContext http, IPortalDb db, PublicationService s, CancellationToken ct) =>
            Results.Ok(await s.RetireAsync(await CallerAsync(http, db, ct), tenantKey, environment, productKey, resourceKey, ct))).WithSummary("Retira la publicación: deja de abrirse en el portal.");

        api.MapPost("/{tenantKey}/{environment}/{productKey}/{resourceKey}/rollback", async (string tenantKey, string environment, string productKey, string resourceKey, Endpoints.RollbackRequest request, HttpContext http, IPortalDb db, PublicationService s, CancellationToken ct) =>
            Results.Ok(await s.RollbackAsync(await CallerAsync(http, db, ct), tenantKey, environment, productKey, resourceKey, request.Version, ct))).WithSummary("Revierte a una versión anterior sin restaurar datos.");
    }

    private static async Task<ServiceCaller> CallerAsync(HttpContext http, IPortalDb db, CancellationToken ct)
    {
        var clientId = http.User.FindFirstValue("client_id") ?? http.User.FindFirstValue("sub") ?? throw AppException.Forbidden();
        var binding = await db.ServiceClients.AsNoTracking().SingleOrDefaultAsync(x => x.ClientId == clientId && x.Kind == Domain.ServiceClientKind.Publisher, ct)
            ?? throw AppException.Forbidden("El cliente no está autorizado como publicador.");
        return new ServiceCaller(clientId, binding.ProductKey);
    }

    public const string Scheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
}
