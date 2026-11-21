using Hemou.Application.Identity.Contracts;
using Mediator;

namespace Hemou.Application.Identity;

public sealed class GetCurrentUserProfileHandler(ICurrentUserAccessor currentUserAccessor)
    : IQueryHandler<GetCurrentUserProfileQuery, UserProfileDto?>
{
    public ValueTask<UserProfileDto?> Handle(
        GetCurrentUserProfileQuery query,
        CancellationToken cancellationToken)
    {
        var user = currentUserAccessor.GetCurrentUser();
        if (user is null)
            return ValueTask.FromResult<UserProfileDto?>(null);

        var dto = new UserProfileDto(
            user.Subject,
            user.DisplayName,
            user.Email,
            user.Roles.Select(r => r.ToString()).ToArray(),
            user.Groups,
            user.AllPrincipals.Select(p => p.ToString()).ToArray());

        return ValueTask.FromResult<UserProfileDto?>(dto);
    }
}
