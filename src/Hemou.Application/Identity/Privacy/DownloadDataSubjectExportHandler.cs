using System.Text.Json;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Conversation.Contracts;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed class DownloadDataSubjectExportHandler(
    IDataSubjectRequestReadStore readStore,
    ICurrentUserAccessor currentUserAccessor,
    IPrivacySettingsProvider privacySettingsProvider,
    IConversationDsrReadStore conversationDsrReadStore,
    IWorkflowDsrReadStore workflowDsrReadStore,
    IKnowledgeDsrReadStore knowledgeDsrReadStore,
    IAuditDsrReadStore auditDsrReadStore,
    TimeProvider? timeProvider = null)
    : IQueryHandler<DownloadDataSubjectExportQuery, Result<DataSubjectExportFileDto>>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public async ValueTask<Result<DataSubjectExportFileDto>> Handle(
        DownloadDataSubjectExportQuery query,
        CancellationToken cancellationToken)
    {
        var currentUser = currentUserAccessor.GetCurrentUser();
        if (currentUser is null)
        {
            return Result.Failure<DataSubjectExportFileDto>(
                new DomainError("privacy.unauthorized", "Authentication is required."));
        }

        var dsr = await readStore.GetByIdAsync(query.RequestId, cancellationToken);
        if (dsr is null)
        {
            return Result.Failure<DataSubjectExportFileDto>(
                new DomainError("privacy.not_found", "Data subject request not found."));
        }

        var isOwner = string.Equals(dsr.SubjectId, currentUser.Subject, StringComparison.Ordinal);
        if (!isOwner && !currentUser.HasRole(HemouRole.Admin))
        {
            return Result.Failure<DataSubjectExportFileDto>(
                new DomainError("privacy.not_found", "Data subject request not found."));
        }

        if (!string.Equals(dsr.Type, nameof(DataSubjectRequestType.Export), StringComparison.Ordinal) ||
            !string.Equals(dsr.Status, nameof(DataSubjectRequestStatus.Completed), StringComparison.Ordinal))
        {
            return Result.Failure<DataSubjectExportFileDto>(
                new DomainError("privacy.export_not_ready", "Export is only available for completed Export requests."));
        }

        var nowUtc = (timeProvider ?? TimeProvider.System).GetUtcNow().ToUniversalTime();
        var maxAge = TimeSpan.FromHours(privacySettingsProvider.GetSettings().DsrExportMaxAgeHours);
        if (dsr.CompletedAtUtc is null || nowUtc - dsr.CompletedAtUtc.Value > maxAge)
        {
            return Result.Failure<DataSubjectExportFileDto>(
                new DomainError("privacy.export_expired", "The DSR export download window has expired."));
        }

        var conversations = await conversationDsrReadStore.ExportSubjectDataAsync(dsr.SubjectId, cancellationToken);
        var workflows = await workflowDsrReadStore.ExportSubjectDataAsync(dsr.SubjectId, cancellationToken);
        var documents = await knowledgeDsrReadStore.ExportSubjectDataAsync(dsr.SubjectId, cancellationToken);
        var auditEntries = await auditDsrReadStore.ExportSubjectDataAsync(dsr.SubjectId, cancellationToken);

        var payload = new DataSubjectExportPayloadDto(
            dsr.Id,
            dsr.SubjectId,
            nowUtc,
            conversations,
            workflows,
            documents,
            auditEntries);

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        return Result.Success(new DataSubjectExportFileDto(
            $"hemou-dsr-export-{dsr.Id:D}.json",
            "application/json",
            json));
    }
}
