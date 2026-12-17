using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record StartWorkflowCommand(
    Guid ConversationId,
    string ToolName,
    string ArgumentsJson,
    IReadOnlyCollection<Guid> InvolvedDocumentIds) : ICommand<Result<ApprovalDetailDto>>;
