namespace Hemou.Application.Workflow.Contracts;

public sealed record WorkflowRunDto(
    Guid Id,
    Guid ConversationId,
    string RequesterPrincipal,
    IReadOnlyList<Guid> InvolvedDocumentIds,
    string Status,
    IReadOnlyList<WorkflowStepDto> Steps,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);
