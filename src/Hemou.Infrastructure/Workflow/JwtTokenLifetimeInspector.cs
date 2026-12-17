using System.IdentityModel.Tokens.Jwt;
using Hemou.Application.Workflow;

namespace Hemou.Infrastructure.Workflow;

public sealed class JwtTokenLifetimeInspector : ITokenLifetimeInspector
{
    public TimeSpan? GetRemainingLifetime(string bearerToken)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
            return null;

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        if (!handler.CanReadToken(bearerToken))
            return null;

        var jwt = handler.ReadJwtToken(bearerToken);
        if (jwt.ValidTo == DateTime.MinValue)
            return null;

        return new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero) - DateTimeOffset.UtcNow;
    }
}
