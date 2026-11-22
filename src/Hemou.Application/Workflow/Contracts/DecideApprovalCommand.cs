using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record DecideApprovalCommand(
    Guid ApprovalId,
    ApprovalDecisionAction Action,
    string? EditedArgsJson = null,
    string? DecisionNote = null) : ICommand<Result<DecideApprovalOutcomeDto>>;
