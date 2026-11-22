using Hemou.Domain.Identity;

namespace Hemou.Application.Identity.Contracts;

public interface ICurrentUserAccessor
{
    string? GetCurrentUserSubject();

    AuthenticatedUser? GetCurrentUser();

    AuthenticatedUser GetRequiredUser();
}
