namespace Hemou.Application.Workflow.Contracts;

public sealed record DecideApprovalOutcomeDto(
    ApprovalDetailDto Approval,
    string? ExecutionResponseJson = null,
    bool ReconfirmationRequired = false,
    bool ReauthorizationRequired = false);
