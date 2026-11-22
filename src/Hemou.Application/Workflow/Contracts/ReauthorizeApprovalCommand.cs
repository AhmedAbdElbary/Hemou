using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record ReauthorizeApprovalCommand(
    Guid ApprovalId) : ICommand<Result<DecideApprovalOutcomeDto>>;
