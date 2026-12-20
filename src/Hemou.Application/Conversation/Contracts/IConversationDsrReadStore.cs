namespace Hemou.Application.Conversation.Contracts;

public interface IConversationDsrReadStore
{
    Task<IReadOnlyList<DsrConversationExportDto>> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default);
}
