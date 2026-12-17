using System.Text.Json;
using Dapper;
using Hemou.Application.Identity.Contracts;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Npgsql;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Conversation;

public sealed class ConversationDsrDeletionOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IDbSession dbSession,
    IDataSubjectDeletionStepTracker? stepTracker = null) : IOutboxConsumer
{
    private const string StepName = "conversation";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ConsumerName => "conversation-dsr-deletion";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!string.Equals(message.EventType, UserDataDeletionRequestedV1.EventTypeName, StringComparison.Ordinal))
            return;

        var evt = JsonSerializer.Deserialize<UserDataDeletionRequestedV1>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize UserDataDeletionRequestedV1 payload.");

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        dbSession.Attach((NpgsqlConnection)conn, (NpgsqlTransaction)tx);
        try
        {
            const string dedupeSql = """
                INSERT INTO hemou_meta.outbox_consumer_dedupe (consumer_name, event_id)
                VALUES (@ConsumerName, @EventId)
                ON CONFLICT (consumer_name, event_id) DO NOTHING;
                """;

            var inserted = await conn.ExecuteAsync(new CommandDefinition(
                dedupeSql,
                new { ConsumerName, message.EventId },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (inserted == 0)
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            const string deleteFeedbackSql = """
                DELETE FROM conversation.message_feedback
                WHERE user_principal = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                deleteFeedbackSql,
                new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId) },
                transaction: tx,
                cancellationToken: cancellationToken));

            const string deleteConversationsSql = """
                DELETE FROM conversation.conversations
                WHERE owner_principal = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                deleteConversationsSql,
                new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId) },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (stepTracker is not null)
                await stepTracker.MarkStepCompletedAsync(evt.RequestId, StepName, cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        finally
        {
            dbSession.Clear();
        }
    }
}
