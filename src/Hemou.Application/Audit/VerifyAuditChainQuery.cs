using Hemou.Domain.Audit;
using Mediator;

namespace Hemou.Application.Audit;

public sealed record VerifyAuditChainQuery : IQuery<AuditVerificationResult>;
