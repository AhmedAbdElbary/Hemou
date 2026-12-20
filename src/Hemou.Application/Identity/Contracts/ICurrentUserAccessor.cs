using Hemou.Domain.Identity;

namespace Hemou.Application.Identity.Contracts;

public interface ICurrentUserAccessor
{
    string? GetCurrentUserSubject();

    AuthenticatedUser? GetCurrentUser();

    AuthenticatedUser GetRequiredUser();

    IReadOnlyList<string> GetCurrentUserAliases() => [];

    CallerIdentityDto? GetCurrentCallerIdentity()
    {
        var user = GetCurrentUser();
        if (user is null)
            return null;

        return new CallerIdentityDto(
            user.Subject,
            user.Roles.Select(r => r.ToString()).ToArray(),
            user.AllPrincipals.Select(p => p.ToString()).ToArray());
    }
}
