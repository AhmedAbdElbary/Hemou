using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed class GetDataSubjectRequestHandler(
    IDataSubjectRequestReadStore readStore,
    ICurrentUserAccessor currentUserAccessor)
    : IQueryHandler<GetDataSubjectRequestQuery, Result<DataSubjectRequestDto>>
{
    public async ValueTask<Result<DataSubjectRequestDto>> Handle(
        GetDataSubjectRequestQuery query,
        CancellationToken cancellationToken)
    {
        var currentUser = currentUserAccessor.GetCurrentUser();
        if (currentUser is null)
        {
            return Result.Failure<DataSubjectRequestDto>(
                new DomainError("privacy.unauthorized", "Authentication is required."));
        }

        var dsr = await readStore.GetByIdAsync(query.RequestId, cancellationToken);
        if (dsr is null)
        {
            return Result.Failure<DataSubjectRequestDto>(
                new DomainError("privacy.not_found", "Data subject request not found."));
        }

        var isOwner = string.Equals(dsr.SubjectId, currentUser.Subject, StringComparison.Ordinal);
        if (!isOwner && !currentUser.HasRole(HemouRole.Admin))
        {
            return Result.Failure<DataSubjectRequestDto>(
                new DomainError("privacy.not_found", "Data subject request not found."));
        }

        return Result.Success(dsr);
    }
}
