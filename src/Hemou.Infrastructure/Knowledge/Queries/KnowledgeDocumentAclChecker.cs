using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Workflow.Contracts;
using Mediator;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class KnowledgeDocumentAclChecker(ISender sender) : IDocumentAclChecker
{
    public async Task<bool> HasAccessToAllAsync(
        IReadOnlyCollection<Guid> documentIds,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        if (documentIds.Count == 0)
            return true;

        if (callerPrincipals.Count == 0)
            return false;

        foreach (var docId in documentIds.Distinct())
        {
            var detail = await sender.Send(new GetDocumentDetailQuery(docId, callerPrincipals), cancellationToken);
            if (detail is null)
                return false;
        }

        return true;
    }
}
