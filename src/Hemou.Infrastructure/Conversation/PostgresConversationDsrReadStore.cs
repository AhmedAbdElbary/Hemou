using Dapper;
using Hemou.Application.Conversation.Contracts;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Conversation;

public sealed class PostgresConversationDsrReadStore(IDbConnectionFactory connectionFactory)
    : IConversationDsrReadStore
{
    public async Task<IReadOnlyList<DsrConversationExportDto>> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        const string convSql = """
            SELECT
                id AS Id,
                title AS Title,
                created_at AS CreatedAtUtc,
                updated_at AS UpdatedAtUtc
            FROM conversation.conversations
            WHERE owner_principal = ANY(@SubjectPrincipals)
            ORDER BY created_at ASC;
            """;

        var convRows = (await conn.QueryAsync<(Guid Id, string Title, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc)>(
            new CommandDefinition(convSql, new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId) }, cancellationToken: cancellationToken))).ToList();

        if (convRows.Count == 0)
            return [];

        var convIds = convRows.Select(c => c.Id).ToArray();

        const string msgSql = """
            SELECT
                id AS Id,
                conversation_id AS ConversationId,
                role AS Role,
                content AS Content,
                created_at AS CreatedAtUtc
            FROM conversation.messages
            WHERE conversation_id = ANY(@ConversationIds)
            ORDER BY created_at ASC;
            """;

        var msgRows = (await conn.QueryAsync<(Guid Id, Guid ConversationId, string Role, string Content, DateTimeOffset CreatedAtUtc)>(
            new CommandDefinition(msgSql, new { ConversationIds = convIds }, cancellationToken: cancellationToken))).ToList();

        var msgIds = msgRows.Select(m => m.Id).ToArray();
        var feedbackByMsg = new Dictionary<Guid, List<DsrFeedbackExportDto>>();

        if (msgIds.Length > 0)
        {
            const string fbSql = """
                SELECT
                    id AS Id,
                    message_id AS MessageId,
                    rating AS Rating,
                    reason_tag AS ReasonTag,
                    comment AS Comment,
                    created_at AS CreatedAtUtc
                FROM conversation.message_feedback
                WHERE message_id = ANY(@MessageIds)
                  AND user_principal = ANY(@SubjectPrincipals)
                ORDER BY created_at ASC;
                """;

            var fbRows = await conn.QueryAsync<(Guid Id, Guid MessageId, string Rating, string? ReasonTag, string? Comment, DateTimeOffset CreatedAtUtc)>(
                new CommandDefinition(fbSql, new { MessageIds = msgIds, SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId) }, cancellationToken: cancellationToken));

            foreach (var fb in fbRows)
            {
                if (!feedbackByMsg.TryGetValue(fb.MessageId, out var list))
                {
                    list = [];
                    feedbackByMsg[fb.MessageId] = list;
                }

                list.Add(new DsrFeedbackExportDto(fb.Id, fb.Rating, fb.ReasonTag, fb.Comment, fb.CreatedAtUtc));
            }
        }

        var msgsByConv = msgRows
            .GroupBy(m => m.ConversationId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<DsrMessageExportDto>)g.Select(m => new DsrMessageExportDto(
                    m.Id,
                    m.Role,
                    m.Content,
                    m.CreatedAtUtc,
                    feedbackByMsg.TryGetValue(m.Id, out var fb) ? fb : [])).ToArray());

        return convRows
            .Select(c => new DsrConversationExportDto(
                c.Id,
                c.Title,
                c.CreatedAtUtc,
                c.UpdatedAtUtc,
                msgsByConv.TryGetValue(c.Id, out var msgs) ? msgs : []))
            .ToArray();
    }
}
