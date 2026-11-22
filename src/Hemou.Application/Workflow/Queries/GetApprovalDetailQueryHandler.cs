using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Identity;
using Mediator;

namespace Hemou.Application.Workflow.Queries;

public sealed class GetApprovalDetailQueryHandler(
    IApprovalReadStore readStore,
    ICurrentUserAccessor currentUserAccessor,
    IUserTokenAccessor userTokenAccessor)
    : IQueryHandler<GetApprovalDetailQuery, ApprovalDetailDto?>
{
    public async ValueTask<ApprovalDetailDto?> Handle(
        GetApprovalDetailQuery query,
        CancellationToken cancellationToken)
    {
        var user = currentUserAccessor.GetCurrentUser();
        if (user is null)
            return null;

        var isApprover = user.Roles.Any(r => r is HemouRole.Approver or HemouRole.Admin);
        var token = userTokenAccessor.GetAccessToken();
        var scopes = string.IsNullOrWhiteSpace(token)
            ? new HashSet<string>(StringComparer.Ordinal)
            : JwtScopeReader.ExtractScopes(token);
        var principals = user.AllPrincipals.Select(p => p.ToString()).ToArray();

        return await readStore.GetApprovalDetailAsync(
            query.ApprovalId,
            user.Subject,
            isApprover,
            scopes,
            principals,
            cancellationToken);
    }
}
