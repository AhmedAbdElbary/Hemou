using Hemou.Domain.Identity;

namespace Hemou.Application.Identity;

public interface ICurrentUserAccessor
{
    AuthenticatedUser? GetCurrentUser();

    AuthenticatedUser GetRequiredUser();
}
