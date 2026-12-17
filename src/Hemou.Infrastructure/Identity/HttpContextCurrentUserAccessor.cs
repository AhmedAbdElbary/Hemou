using System.Security.Claims;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Identity;

public sealed class HttpContextCurrentUserAccessor(
    IHttpContextAccessor httpContextAccessor,
    IOptions<AuthOptions> authOptions) : ICurrentUserAccessor
{
    public string? GetCurrentUserSubject() => GetCurrentUser()?.Subject;

    public AuthenticatedUser? GetCurrentUser()
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal?.Identity is not { IsAuthenticated: true })
            return null;

        var subject = principal.FindFirst("sub")?.Value
            ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(subject))
            return null;

        var displayName = principal.FindFirst("name")?.Value
            ?? principal.FindFirst("preferred_username")?.Value
            ?? principal.Identity.Name
            ?? subject;

        var email = principal.FindFirst("email")?.Value
            ?? principal.FindFirst(ClaimTypes.Email)?.Value;

        var roleClaimType = authOptions.Value.RoleClaimType;
        var roles = principal.Claims
            .Where(c => string.Equals(c.Type, roleClaimType, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c.Type, ClaimTypes.Role, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase))
            .Select(c => Enum.TryParse<HemouRole>(c.Value, ignoreCase: true, out var role) ? role : (HemouRole?)null)
            .Where(r => r.HasValue)
            .Select(r => r!.Value)
            .Distinct()
            .ToArray();

        var groupClaimType = authOptions.Value.GroupClaimType;
        var groups = principal.Claims
            .Where(c => string.Equals(c.Type, groupClaimType, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c.Type, "groups", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .ToArray();

        return new AuthenticatedUser(subject, displayName, email, roles, groups);
    }

    public AuthenticatedUser GetRequiredUser() =>
        GetCurrentUser() ?? throw new UnauthorizedAccessException("Authenticated user context is required.");

    public IReadOnlyList<string> GetCurrentUserAliases()
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal?.Identity is not { IsAuthenticated: true })
            return [];

        var candidates = new List<string?>
        {
            principal.FindFirst("name")?.Value,
            principal.FindFirst("preferred_username")?.Value,
            principal.FindFirst("email")?.Value,
            principal.FindFirst(ClaimTypes.Email)?.Value
        };

        var givenName = principal.FindFirst("given_name")?.Value ?? principal.FindFirst(ClaimTypes.GivenName)?.Value;
        var familyName = principal.FindFirst("family_name")?.Value ?? principal.FindFirst(ClaimTypes.Surname)?.Value;
        if (!string.IsNullOrWhiteSpace(givenName) && !string.IsNullOrWhiteSpace(familyName))
            candidates.Add($"{givenName.Trim()} {familyName.Trim()}");

        return candidates
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .Where(c => c.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
