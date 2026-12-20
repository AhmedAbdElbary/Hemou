using System.Text.Json;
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
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, title, created_at, updated_at
            FROM conversation.conversations
            WHERE owner_principal = @owner
            ORDER BY updated_at DESC, id ASC;
            """,
            conn);
        cmd.Parameters.AddWithValue("owner", ownerPrincipal.Trim());

        var rows = new List<ConversationSummaryDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ConversationSummaryDto(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return rows;
    }

    public async Task<ConversationDetailDto?> GetAsync(
        Guid conversationId,
        string ownerPrincipal,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ownerPrincipal))
            return null;

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);

        ConversationSummaryDto? header = null;
        await using (var headerCmd = new NpgsqlCommand(
            """
            SELECT id, title, created_at, updated_at
            FROM conversation.conversations
            WHERE id = @id
              AND owner_principal = @owner;
            """,
            conn))
        {
            headerCmd.Parameters.AddWithValue("id", conversationId);
            headerCmd.Parameters.AddWithValue("owner", ownerPrincipal.Trim());

            await using var reader = await headerCmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                header = new ConversationSummaryDto(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetFieldValue<DateTimeOffset>(2),
                    reader.GetFieldValue<DateTimeOffset>(3));
            }
        }

        if (header is null)
            return null;

        var msgRows = new List<(Guid Id, string Role, string Content, DateTimeOffset CreatedAtUtc)>();
        await using (var msgCmd = new NpgsqlCommand(
            """
            SELECT id, role, content, created_at
            FROM conversation.messages
            WHERE conversation_id = @id
            ORDER BY created_at ASC, id ASC;
            """,
            conn))
        {
            msgCmd.Parameters.AddWithValue("id", conversationId);
            await using var reader = await msgCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                msgRows.Add((
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetFieldValue<DateTimeOffset>(3)));
            }
        }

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
                    snippet,
                    loc?.Code is null
                        ? null
                        : new CodeCitationDto(
                            loc.Code.RepositoryName,
                            loc.Code.RelativePath,
                            loc.Code.CommitSha,
                            loc.Code.StartLine,
                            loc.Code.EndLine,
                            loc.Code.SymbolName,
                            loc.Code.Citation),
                    loc?.IndexProfile ?? (loc?.Code is not null ? "code" : "docs"),
                    loc?.Api is null
                        ? null
                        : new ApiCitationDto(
                            loc.Api.ContractId.ToString(),
                            loc.Api.RelativePath,
                            loc.Api.CommitSha,
                            loc.Api.OperationIdentifier,
                            loc.Api.OperationKind,
                            loc.Api.MethodOrDirection,
                            loc.Api.PathOrTopic,
                            loc.Api.Citation),
                    loc?.GraphSeedNodeId);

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
