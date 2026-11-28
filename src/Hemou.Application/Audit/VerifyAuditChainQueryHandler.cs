using Hemou.Domain.Audit;
using Mediator;

namespace Hemou.Application.Audit;

public sealed class VerifyAuditChainQueryHandler(IAuditReadStore readStore)
    : IQueryHandler<VerifyAuditChainQuery, AuditVerificationResult>
{
    public async ValueTask<AuditVerificationResult> Handle(
        VerifyAuditChainQuery query,
        CancellationToken cancellationToken)
    {
        var entries = await readStore.GetAllForVerificationAsync(cancellationToken);
        return AuditChainVerifier.Verify(entries);
    }
}
