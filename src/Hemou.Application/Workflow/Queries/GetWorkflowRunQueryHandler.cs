using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow.Contracts;
using Mediator;

namespace Hemou.Application.Workflow.Queries;

public sealed class GetWorkflowRunQueryHandler(
    IApprovalReadStore readStore,
    ICurrentUserAccessor currentUserAccessor,
    IUserTokenAccessor userTokenAccessor)
    : IQueryHandler<GetWorkflowRunQuery, WorkflowRunDto?>
{
    public async ValueTask<WorkflowRunDto?> Handle(
        GetWorkflowRunQuery query,
        CancellationToken cancellationToken)
    {
        var user = currentUserAccessor.GetCurrentCallerIdentity();
        if (user is null)
            return null;

        var isApprover = user.Roles.Any(r =>
            string.Equals(r, "Approver", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase));
        var token = userTokenAccessor.GetAccessToken();
        var scopes = string.IsNullOrWhiteSpace(token)
            ? new HashSet<string>(StringComparer.Ordinal)
            : JwtScopeReader.ExtractScopes(token);

        return await readStore.GetWorkflowRunAsync(
            query.WorkflowRunId,
            user.Subject,
            isApprover,
            scopes,
            user.Principals,
            cancellationToken);
    }
}
