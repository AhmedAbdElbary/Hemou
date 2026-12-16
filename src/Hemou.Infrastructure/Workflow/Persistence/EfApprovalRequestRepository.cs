using Dapper;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hemou.Infrastructure.Workflow.Persistence;

public sealed class EfApprovalRequestRepository(
    HemouWriteDbContext dbContext,
    NpgsqlDataSource dataSource) : IApprovalRequestRepository
{
    public async Task<ApprovalRequest?> GetByIdAsync(ApprovalId id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<ApprovalRequest>()
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ApprovalRequest>> ListByStatusAsync(
        ApprovalStatus status,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<ApprovalRequest>()
            .Where(r => r.Status == status)
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<ApprovalRequest>> ListTransitionedSinceAsync(
        DateTimeOffset cursorUtc,
        Guid cursorId,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        var limit = Math.Max(1, batchSize);
        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
        var ids = (await conn.QueryAsync<Guid>(new CommandDefinition(
            """
            SELECT id
            FROM workflow.approval_requests
            WHERE status <> 'Pending'
              AND (status_updated_at > @CursorUtc
                   OR (status_updated_at = @CursorUtc AND id > @CursorId))
            ORDER BY status_updated_at ASC, id ASC
            LIMIT @Limit;
            """,
            new { CursorUtc = cursorUtc, CursorId = cursorId, Limit = limit },
            cancellationToken: cancellationToken))).ToArray();

        if (ids.Length == 0)
            return [];

        var approvalIds = ids.Select(ApprovalId.From).ToArray();
        var rows = await dbContext.Set<ApprovalRequest>()
            .AsNoTracking()
            .Where(r => approvalIds.Contains(r.Id))
            .ToArrayAsync(cancellationToken);

        var byId = rows.ToDictionary(r => r.Id.Value);
        var ordered = new List<ApprovalRequest>(ids.Length);
        foreach (var id in ids)
        {
            if (byId.TryGetValue(id, out var row))
                ordered.Add(row);
        }

        return ordered;
    }

    public Task AddAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
    {
        dbContext.Set<ApprovalRequest>().Add(request);
        return Task.CompletedTask;
    }

    public async Task<bool> TryClaimAsync(
        ApprovalRequest request,
        int expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE workflow.approval_requests
            SET status = @status,
                approver_principal = @approver,
                decided_at = @decided_at,
                execution_intent_recorded_at = @intent_at,
                decision_note = @note,
                status_updated_at = @status_updated_at,
                row_version = @new_row_version
            WHERE id = @id
              AND status IN ('Pending', 'ReconfirmationRequired', 'AwaitingReauthorization')
              AND row_version = @expected_row_version
              AND payload_hash = @payload_hash;
            """,
            conn);

        cmd.Parameters.AddWithValue("status", request.Status.ToString());
        cmd.Parameters.AddWithValue("approver", (object?)request.ApproverPrincipal?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("decided_at", (object?)request.DecidedAtUtc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("intent_at", (object?)request.ExecutionIntentRecordedAtUtc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("note", (object?)request.DecisionNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("status_updated_at", request.StatusUpdatedAtUtc);
        cmd.Parameters.AddWithValue("new_row_version", request.RowVersion);
        cmd.Parameters.AddWithValue("id", request.Id.Value);
        cmd.Parameters.AddWithValue("expected_row_version", expectedRowVersion);
        cmd.Parameters.AddWithValue("payload_hash", request.PayloadHash);

        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected != 1)
            return false;

        var entry = dbContext.Entry(request);
        if (entry.State != EntityState.Detached)
            dbContext.ChangeTracker.AcceptAllChanges();

        return true;
    }

    public async Task UpdateAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
    {
        var entry = dbContext.Entry(request);
        if (entry.State == EntityState.Detached)
            dbContext.Set<ApprovalRequest>().Update(request);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("Approval request was modified concurrently.", ex);
        }
    }
}
