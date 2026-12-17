using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

namespace Hemou.Infrastructure.Identity;

public sealed class AuthOptions
{
    public const string SectionName = "Hemou:Auth";

    public string Authority { get; init; } = string.Empty;

    public string? PublicAuthority { get; init; }

    public string BrowserClientId { get; init; } = "hemou-web";

    public string BrowserScope { get; init; } =
        "openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write";

    [Required]
    public string Audience { get; init; } = "hemou-api";

    public string[] ValidIssuers { get; init; } = [];

    public bool RequireHttpsMetadata { get; init; } = true;

    public string RoleClaimType { get; init; } = ClaimTypes.Role;

    public string GroupClaimType { get; init; } = "groups";

    [Range(0, 300)]
    public int ClockSkewSeconds { get; init; } = 30;
}
