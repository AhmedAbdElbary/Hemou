namespace Hemou.Infrastructure.Workflow.Persistence;

internal sealed class WorkflowRunReadRow
{
    public Guid Id { get; init; }
    public Guid ConversationId { get; init; }
    public string RequesterPrincipal { get; init; } = string.Empty;
    public Guid[] InvolvedDocumentIds { get; init; } = [];
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; }
}
