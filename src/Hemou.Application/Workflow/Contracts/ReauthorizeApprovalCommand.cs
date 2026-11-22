using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record ReauthorizeApprovalCommand(
    Guid ApprovalId,
    int ExpectedRowVersion,
    string ExpectedPayloadHash) : ICommand<Result<DecideApprovalOutcomeDto>>;
