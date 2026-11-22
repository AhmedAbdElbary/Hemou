using Mediator;

namespace Hemou.Application.Identity;

public sealed record GetCurrentUserProfileQuery : IQuery<UserProfileDto?>;
