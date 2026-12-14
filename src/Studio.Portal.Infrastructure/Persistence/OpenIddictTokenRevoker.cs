using OpenIddict.Abstractions;
using Studio.Portal.Application.Abstractions;

namespace Studio.Portal.Infrastructure.Persistence;

/// <summary>Revoca autorizaciones y tokens (refresh, códigos) emitidos a aplicaciones para un usuario.</summary>
public sealed class OpenIddictTokenRevoker(IOpenIddictTokenManager tokens, IOpenIddictAuthorizationManager authorizations) : ITokenRevoker
{
    public async Task RevokeUserTokensAsync(Guid userId, CancellationToken cancellationToken)
    {
        var subject = userId.ToString();
        await foreach (var authorization in authorizations.FindBySubjectAsync(subject, cancellationToken))
            await authorizations.TryRevokeAsync(authorization, cancellationToken);
        await foreach (var token in tokens.FindBySubjectAsync(subject, cancellationToken))
            await tokens.TryRevokeAsync(token, cancellationToken);
    }
}
