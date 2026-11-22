using Hemou.Application.Workflow.Contracts;

namespace Hemou.Api.Endpoints;

public sealed record DecideApprovalHttpRequest(
    ApprovalDecisionAction Action,
    string? EditedArgsJson = null,
    string? DecisionNote = null);
