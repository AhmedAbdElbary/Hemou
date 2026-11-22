using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Hemou.Infrastructure.Identity;

internal static class KeycloakJwtClaimsHelper
{
    public static Task MapRealmRolesOnTokenValidated(
        TokenValidatedContext context,
        string roleClaimType)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity)
            return Task.CompletedTask;

        var realmAccessClaim = identity.FindFirst("realm_access");
        if (realmAccessClaim is null || string.IsNullOrWhiteSpace(realmAccessClaim.Value))
            return Task.CompletedTask;

        try
        {
            using var doc = JsonDocument.Parse(realmAccessClaim.Value);
            if (!doc.RootElement.TryGetProperty("roles", out var rolesElement) ||
                rolesElement.ValueKind != JsonValueKind.Array)
            {
                return Task.CompletedTask;
            }

            foreach (var roleElement in rolesElement.EnumerateArray())
            {
                if (roleElement.ValueKind != JsonValueKind.String)
                    continue;

                var roleName = roleElement.GetString();
                if (string.IsNullOrWhiteSpace(roleName))
                    continue;

                if (!identity.HasClaim(roleClaimType, roleName))
                    identity.AddClaim(new Claim(roleClaimType, roleName));
            }
        }
        catch (JsonException)
        {
            // Ignore malformed realm_access claim; standard role claims still apply.
        }

        return Task.CompletedTask;
    }
}
