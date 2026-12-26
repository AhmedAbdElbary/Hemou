using Hemou.Application.Audit.Contracts;
using Hemou.Application.Conversation.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Workflow.Contracts;

namespace Hemou.Application.Identity.Privacy;

public sealed record DataSubjectExportPayloadDto(
    Guid RequestId,
    string SubjectId,
    DateTimeOffset GeneratedAtUtc,
    IReadOnlyList<DsrConversationExportDto> Conversations,
    DsrWorkflowExportDto Workflows,
    IReadOnlyList<DsrDocumentExportDto> Documents,
    IReadOnlyList<DsrAuditEntryExportDto> AuditEntries);
