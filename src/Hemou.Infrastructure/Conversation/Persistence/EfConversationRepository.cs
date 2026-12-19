using System.Text.Json;
using Hemou.Domain.Conversation;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Hemou.Infrastructure.Conversation.Persistence;

public sealed class EfConversationRepository(
    HemouWriteDbContext dbContext,
    IDbSession dbSession,
    NpgsqlDataSource dataSource) : IConversationRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<Domain.Conversation.Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var conversation = await dbContext.Set<Domain.Conversation.Conversation>()
            .Include(c => c.Messages)
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (conversation is null || conversation.Messages.Count == 0)
            return conversation;

        var msgIds = conversation.Messages.Select(m => m.Id).ToArray();
        var citationsByMessage = new Dictionary<Guid, List<Citation>>();

        var ownsConnection = dbSession.Connection is null;
        var conn = dbSession.Connection ?? await dataSource.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT message_id, chunk_id, document_id, locator::text, quote_snippet
                FROM conversation.message_citations
                WHERE message_id = ANY(@msg_ids);
                """,
                conn,
                dbSession.Transaction);

            cmd.Parameters.Add(new NpgsqlParameter("msg_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = msgIds });

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var messageId = reader.GetGuid(0);
                var chunkId = reader.GetGuid(1);
                var documentId = reader.GetGuid(2);
                var locatorJson = reader.GetString(3);
                var quoteSnippet = reader.GetString(4);

                var locator = JsonSerializer.Deserialize<StoredCitationLocator>(locatorJson, JsonOptions);
                var citation = new Citation(
                    chunkId,
                    documentId,
                    locator?.Title ?? string.Empty,
                    locator?.DocNumber,
                    locator?.Revision,
                    locator?.Clause,
                    locator?.Page,
                    locator?.BboxLeft,
                    locator?.BboxBottom,
                    locator?.BboxRight,
                    locator?.BboxTop,
                    quoteSnippet,
                    locator?.Code is null
                        ? null
                        : new CodeCitation(
                            locator.Code.RepositoryName,
                            locator.Code.RelativePath,
                            locator.Code.CommitSha,
                            locator.Code.StartLine,
                            locator.Code.EndLine,
                            locator.Code.SymbolName,
                            locator.Code.Citation),
                    locator?.IndexProfile ?? (locator?.Code is not null ? "code" : "docs"),
                    locator?.Api is null
                        ? null
                        : new ApiCitation(
                            locator.Api.ContractId,
                            locator.Api.RelativePath,
                            locator.Api.CommitSha,
                            locator.Api.OperationIdentifier,
                            locator.Api.OperationKind,
                            locator.Api.MethodOrDirection,
                            locator.Api.PathOrTopic,
                            locator.Api.Citation),
                    locator?.GraphSeedNodeId);

                if (!citationsByMessage.TryGetValue(messageId, out var list))
                {
                    list = [];
                    citationsByMessage[messageId] = list;
                }

                list.Add(citation);
            }
        }
        finally
        {
            if (ownsConnection)
                await conn.DisposeAsync();
        }

        foreach (var msg in conversation.Messages)
        {
            if (citationsByMessage.TryGetValue(msg.Id, out var list))
                msg.LoadCitations(list);
        }

        return conversation;
    }

    public async Task<Domain.Conversation.Conversation?> GetByMessageIdAsync(
        Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var conversationId = await dbContext.Set<Domain.Conversation.Conversation>()
            .Where(c => c.Messages.Any(m => m.Id == messageId))
            .Select(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return conversationId == Guid.Empty
            ? null
            : await GetAsync(conversationId, cancellationToken);
    }

    public void Add(Domain.Conversation.Conversation conversation) =>
        dbContext.Set<Domain.Conversation.Conversation>().Add(conversation);

    public void Remove(Domain.Conversation.Conversation conversation) =>
        dbContext.Set<Domain.Conversation.Conversation>().Remove(conversation);

    public async Task SaveCitationsAsync(
        Guid messageId,
        IReadOnlyList<Citation> citations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(citations);
        if (citations.Count == 0)
            return;

        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to save citations.");

        foreach (var citation in citations)
        {
            var locatorPayload = JsonSerializer.Serialize(
                new StoredCitationLocator(
                    citation.Title,
                    citation.DocNumber,
                    citation.Revision,
                    citation.SectionOrClause,
                    citation.Page,
                    citation.BboxLeft,
                    citation.BboxBottom,
                    citation.BboxRight,
                    citation.BboxTop,
                    citation.Code is null
                        ? null
                        : new StoredCodeCitation(
                            citation.Code.RepositoryName,
                            citation.Code.RelativePath,
                            citation.Code.CommitSha,
                            citation.Code.StartLine,
                            citation.Code.EndLine,
                            citation.Code.SymbolName,
                            citation.Code.Citation),
                    citation.IndexProfile,
                    citation.Api is null
                        ? null
                        : new StoredApiCitation(
                            citation.Api.ContractId,
                            citation.Api.RelativePath,
                            citation.Api.CommitSha,
                            citation.Api.OperationIdentifier,
                            citation.Api.OperationKind,
                            citation.Api.MethodOrDirection,
                            citation.Api.PathOrTopic,
                            citation.Api.Citation),
                    citation.GraphSeedNodeId),
                JsonOptions);

            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO conversation.message_citations
                    (id, message_id, chunk_id, document_id, locator, quote_snippet)
                VALUES
                    (@id, @message_id, @chunk_id, @document_id, @locator, @quote_snippet);
                """,
                dbSession.Connection,
                dbSession.Transaction);

            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("message_id", messageId);
            cmd.Parameters.AddWithValue("chunk_id", citation.ChunkId);
            cmd.Parameters.AddWithValue("document_id", citation.DocumentId);
            cmd.Parameters.Add(new NpgsqlParameter("locator", NpgsqlDbType.Jsonb) { Value = locatorPayload });
            cmd.Parameters.AddWithValue("quote_snippet", citation.QuoteSnippet);

            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task UpsertFeedbackAsync(
        Guid messageId,
        Feedback feedback,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(feedback);

        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to save feedback.");

        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO conversation.message_feedback
                (id, message_id, user_principal, rating, reason_tag, comment, created_at)
            VALUES
                (@id, @message_id, @user_principal, @rating, @reason_tag, @comment, @created_at)
            ON CONFLICT (message_id, user_principal)
            DO UPDATE SET
                rating = EXCLUDED.rating,
                reason_tag = EXCLUDED.reason_tag,
                comment = EXCLUDED.comment,
                created_at = EXCLUDED.created_at;
            """,
            dbSession.Connection,
            dbSession.Transaction);

        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("message_id", messageId);
        cmd.Parameters.AddWithValue("user_principal", feedback.UserPrincipal);
        cmd.Parameters.AddWithValue("rating", feedback.Rating.ToString());
        cmd.Parameters.AddWithValue("reason_tag", (object?)feedback.ReasonTag ?? DBNull.Value);
        cmd.Parameters.AddWithValue("comment", (object?)feedback.Comment ?? DBNull.Value);
        cmd.Parameters.AddWithValue("created_at", feedback.CreatedAtUtc);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
