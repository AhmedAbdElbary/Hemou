using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed class ListDataSubjectRequestsHandler(
    IDataSubjectRequestReadStore readStore,
    ICurrentUserAccessor currentUserAccessor)
    : IQueryHandler<ListDataSubjectRequestsQuery, Result<IReadOnlyList<DataSubjectRequestDto>>>
{
    public async ValueTask<Result<IReadOnlyList<DataSubjectRequestDto>>> Handle(
        ListDataSubjectRequestsQuery query,
        CancellationToken cancellationToken)
    {
        var currentUser = currentUserAccessor.GetCurrentUser();
        if (currentUser is null)
        {
            return Result.Failure<IReadOnlyList<DataSubjectRequestDto>>(
                new DomainError("privacy.unauthorized", "Authentication is required."));
        }

        var isAdmin = currentUser.HasRole(HemouRole.Admin);
        string? filterSubjectId;

        if (string.IsNullOrWhiteSpace(query.SubjectId))
        {
            filterSubjectId = isAdmin ? null : currentUser.Subject;
        }
        else
        {
            var requestedSubject = query.SubjectId.Trim();
            if (!isAdmin && !string.Equals(requestedSubject, currentUser.Subject, StringComparison.Ordinal))
            {
                return Result.Failure<IReadOnlyList<DataSubjectRequestDto>>(
                    new DomainError("privacy.forbidden", "Only Admin may list data subject requests for another user."));
            }

            filterSubjectId = requestedSubject;
        }

        var items = await readStore.ListAsync(filterSubjectId, cancellationToken);
        return Result.Success(items);
    }
}
