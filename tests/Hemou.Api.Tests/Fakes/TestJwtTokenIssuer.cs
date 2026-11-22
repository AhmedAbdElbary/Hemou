using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Hemou.Api.Tests.Fakes;

public static class TestJwtTokenIssuer
{
    public const string Issuer = "https://hemou-test-idp.local/realms/hemou";
    public const string Audience = "hemou-api";

    private static readonly RSA RsaKey = RSA.Create(2048);
    public static RsaSecurityKey SecurityKey { get; } = new(RsaKey) { KeyId = "hemou-test-key-1" };

    public static string IssueToken(
        string subject,
        string[] roles,
        string[]? groups = null,
        string? audience = null,
        string? issuer = null,
        TimeSpan? lifetime = null,
        bool useRealmAccessClaim = true)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new("sub", subject),
            new("preferred_username", subject),
            new("name", subject),
            new("email", $"{subject}@hemou.local")
        };

        if (useRealmAccessClaim)
        {
            var realmAccessJson = JsonSerializer.Serialize(new { roles });
            claims.Add(new Claim("realm_access", realmAccessJson, JsonClaimValueTypes.Json));
        }
        else
        {
            foreach (var role in roles)
                claims.Add(new Claim(ClaimTypes.Role, role));
        }

        if (groups is not null)
        {
            foreach (var group in groups)
                claims.Add(new Claim("groups", group));
        }

        var credentials = new SigningCredentials(SecurityKey, SecurityAlgorithms.RsaSha256);
        var effectiveLifetime = lifetime ?? TimeSpan.FromMinutes(15);
        var notBefore = effectiveLifetime < TimeSpan.Zero ? now.AddMinutes(-30) : now.AddMinutes(-1);
        var expires = now.Add(effectiveLifetime);

        var token = new JwtSecurityToken(
            issuer: issuer ?? Issuer,
            audience: audience ?? Audience,
            claims: claims,
            notBefore: notBefore,
            expires: expires,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
