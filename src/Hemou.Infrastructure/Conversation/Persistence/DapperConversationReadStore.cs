using System.Text.Json;
using Dapper;
using Hemou.Application.Conversation;
using Npgsql;
using NpgsqlTypes;

namespace Hemou.Infrastructure.Conversation.Persistence;

public sealed class DapperConversationReadStore(NpgsqlDataSource dataSource) : IConversationReadStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<ConversationSummaryDto>> ListAsync(
        string ownerPrincipal,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ownerPrincipal))
            return [];

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<ConversationSummaryDto>(
            """
            SELECT
                id AS Id,
                title AS Title,
                created_at AS CreatedAtUtc,
                updated_at AS UpdatedAtUtc
            FROM conversation.conversations
            WHERE owner_principal = @owner
            ORDER BY updated_at DESC, id ASC;
            """,
            new { owner = ownerPrincipal.Trim() });

        return rows.ToArray();
    }

    public async Task<ConversationDetailDto?> GetAsync(
        Guid conversationId,
        string ownerPrincipal,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ownerPrincipal))
            return null;

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);

        var header = await conn.QuerySingleOrDefaultAsync<ConversationSummaryDto>(
            """
            SELECT
                id AS Id,
                title AS Title,
                created_at AS CreatedAtUtc,
                updated_at AS UpdatedAtUtc
            FROM conversation.conversations
            WHERE id = @id
              AND owner_principal = @owner;
            """,
            new { id = conversationId, owner = ownerPrincipal.Trim() });

        if (header is null)
            return null;

        var msgRows = (await conn.QueryAsync<(Guid Id, string Role, string Content, DateTimeOffset CreatedAtUtc)>(
            """
            SELECT id, role, content, created_at
            FROM conversation.messages
            WHERE conversation_id = @id
            ORDER BY created_at ASC, id ASC;
            """,
            new { id = conversationId })).ToList();

        var citationsByMessage = new Dictionary<Guid, List<CitationEventDto>>();
        if (msgRows.Count > 0)
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT message_id, chunk_id, document_id, locator::text, quote_snippet
                FROM conversation.message_citations
                WHERE message_id = ANY(@msg_ids);
                """,
                conn);

            cmd.Parameters.Add(new NpgsqlParameter("msg_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
            {
                Value = msgRows.Select(m => m.Id).ToArray()
            });

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var msgId = reader.GetGuid(0);
                var chunkId = reader.GetGuid(1);
                var docId = reader.GetGuid(2);
                var locatorJson = reader.GetString(3);
                var snippet = reader.GetString(4);

                var loc = JsonSerializer.Deserialize<StoredCitationLocator>(locatorJson, JsonOptions);
                var dto = new CitationEventDto(
                    chunkId,
                    docId,
                    loc?.Title ?? string.Empty,
                    loc?.DocNumber,
                    loc?.Revision,
                    loc?.Clause,
                    loc?.Page,
                    loc?.BboxLeft,
                    loc?.BboxBottom,
                    loc?.BboxRight,
                    loc?.BboxTop,
                    snippet);

                if (!citationsByMessage.TryGetValue(msgId, out var list))
                {
                    list = [];
                    citationsByMessage[msgId] = list;
                }

                list.Add(dto);
            }
        }

        var messages = msgRows.Select(m => new ConversationMessageDto(
            m.Id,
            m.Role,
            m.Content,
            m.CreatedAtUtc,
            citationsByMessage.TryGetValue(m.Id, out var cits) ? cits : []))
            .ToArray();

        return new ConversationDetailDto(
            header.Id,
            header.Title,
            header.CreatedAtUtc,
            header.UpdatedAtUtc,
            messages);
    }
}
