using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Hemou.Security.Tests;

public static class SecurityTestJwtIssuer
{
    public const string Issuer = "https://hemou-sec-idp.local/realms/hemou";
    public const string ApiAudience = "hemou-api";

    private static readonly RSA Rsa = RSA.Create(2048);
    public static RsaSecurityKey SecurityKey { get; } = new(Rsa) { KeyId = "sec-test-key-1" };

    public static string IssueToken(
        string subject,
        string[] roles,
        string[]? groups = null,
        string scope = "openid profile email",
        string audience = ApiAudience,
        TimeSpan? lifetime = null)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new("sub", subject),
            new("preferred_username", subject),
            new("scope", scope),
            new("realm_access", JsonSerializer.Serialize(new { roles }), JsonClaimValueTypes.Json)
        };

        if (groups is not null)
        {
            foreach (var g in groups)
                claims.Add(new Claim("groups", g));
        }

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: audience,
            claims: claims,
            notBefore: now.AddMinutes(-1),
            expires: now.Add(lifetime ?? TimeSpan.FromMinutes(15)),
            signingCredentials: new SigningCredentials(SecurityKey, SecurityAlgorithms.RsaSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
