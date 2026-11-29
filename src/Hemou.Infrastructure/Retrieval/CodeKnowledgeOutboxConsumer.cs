using System.Text.Json;
using Dapper;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Retrieval;

public sealed class CodeKnowledgeOutboxConsumer(
    IDbConnectionFactory connectionFactory) : IOutboxConsumer
{
    private const string CodeSourceContext = "code";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ConsumerName => "retrieval-code-knowledge";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.EventType is not (
            RepositoryAclChangedV1.EventTypeName or
            CodeUnitRemovedV1.EventTypeName or
            CodeUnitIndexedV1.EventTypeName))
        {
            return;
        }

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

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

        switch (message.EventType)
        {
            case RepositoryAclChangedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<RepositoryAclChangedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize RepositoryAclChangedV1 payload.");

                if (evt.CodeUnitIds.Count > 0 && evt.AllowedPrincipals.Count > 0)
                {
                    const string updateAclSql = """
                        UPDATE retrieval.chunks
                        SET allowed_principals = @AllowedPrincipals
                        WHERE source_context = @SourceContext
                          AND source_entity_id = ANY(@SourceEntityIds);
                        """;

                    await conn.ExecuteAsync(new CommandDefinition(
                        updateAclSql,
                        new
                        {
                            SourceContext = CodeSourceContext,
                            SourceEntityIds = evt.CodeUnitIds.ToArray(),
                            AllowedPrincipals = evt.AllowedPrincipals.ToArray()
                        },
                        transaction: tx,
                        cancellationToken: cancellationToken));
                }

                break;
            }
            case CodeUnitRemovedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<CodeUnitRemovedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize CodeUnitRemovedV1 payload.");

                const string deleteSql = """
                    DELETE FROM retrieval.chunks
                    WHERE source_context = @SourceContext
                      AND source_entity_id = @SourceEntityId;
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    deleteSql,
                    new
                    {
                        SourceContext = CodeSourceContext,
                        SourceEntityId = evt.CodeUnitId
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));
                break;
            }
            case CodeUnitIndexedV1.EventTypeName:
                // Phase B adds AST chunking and code-profile embedding here.
                break;
        }

        await tx.CommitAsync(cancellationToken);
    }
}
