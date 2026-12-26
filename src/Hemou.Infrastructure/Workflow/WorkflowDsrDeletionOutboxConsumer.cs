using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Hemou.Application.Identity.Contracts;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Npgsql;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class WorkflowDsrDeletionOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IDbSession dbSession,
    IDataSubjectDeletionStepTracker? stepTracker = null) : IOutboxConsumer
{
    private const string StepName = "workflow";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ConsumerName => "workflow-dsr-deletion";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!string.Equals(message.EventType, UserDataDeletionRequestedV1.EventTypeName, StringComparison.Ordinal))
            return;

        var evt = JsonSerializer.Deserialize<UserDataDeletionRequestedV1>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize UserDataDeletionRequestedV1 payload.");

        var pseudonym = Pseudonymize(evt.SubjectId);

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

            // Delete non-evidential workflow runs requested by the subject (cascades to workflow_steps and non-evidential approvals).
            const string deleteNonEvidentialRunsSql = """
                DELETE FROM workflow.workflow_runs r
                WHERE r.requester_principal = ANY(@SubjectPrincipals)
                  AND r.status IN ('Running', 'WaitingForApproval', 'Cancelled', 'Failed')
                  AND NOT EXISTS (
                      SELECT 1
                      FROM workflow.approval_requests a
                      WHERE a.workflow_run_id = r.id
                        AND a.status IN ('Executed', 'Rejected')
                  );
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                deleteNonEvidentialRunsSql,
                new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId) },
                transaction: tx,
                cancellationToken: cancellationToken));

            // Pseudonymize actor fields on retained evidential workflow runs and approval requests.
            const string pseudonymizeRunsSql = """
                UPDATE workflow.workflow_runs
                SET requester_principal = @Pseudonym,
                    updated_at = now()
                WHERE requester_principal = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                pseudonymizeRunsSql,
                new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId), Pseudonym = pseudonym },
                transaction: tx,
                cancellationToken: cancellationToken));

            const string pseudonymizeApprovalsSql = """
                UPDATE workflow.approval_requests
                SET requester_principal = CASE WHEN requester_principal = ANY(@SubjectPrincipals) THEN @Pseudonym ELSE requester_principal END,
                    approver_principal = CASE WHEN approver_principal = ANY(@SubjectPrincipals) THEN @Pseudonym ELSE approver_principal END,
                    executor_principal = CASE WHEN executor_principal = ANY(@SubjectPrincipals) THEN @Pseudonym ELSE executor_principal END
                WHERE requester_principal = ANY(@SubjectPrincipals)
                   OR approver_principal = ANY(@SubjectPrincipals)
                   OR executor_principal = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                pseudonymizeApprovalsSql,
                new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId), Pseudonym = pseudonym },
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

    private static string Pseudonymize(string subjectId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(subjectId));
        return $"dsr-erased:{Convert.ToHexString(hash)[..12].ToLowerInvariant()}";
    }
}
