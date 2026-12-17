using Hemou.Application.Workflow.Contracts;

namespace Hemou.Api.Endpoints;

public sealed record DecideApprovalHttpRequest(
    ApprovalDecisionAction? Action,
    int ExpectedRowVersion,
    string ExpectedPayloadHash,
    string? EditedArgsJson = null,
    string? DecisionNote = null);
