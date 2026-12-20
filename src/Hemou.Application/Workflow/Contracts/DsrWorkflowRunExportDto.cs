namespace Hemou.Application.Workflow.Contracts;

public sealed record DsrWorkflowRunExportDto(
    Guid Id,
    Guid ConversationId,
    string RequesterPrincipal,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);
