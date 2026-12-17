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
        var cursorApprovalId = new ApprovalId(cursorId);
        return await dbContext.Set<ApprovalRequest>()
            .AsNoTracking()
            .Where(r => r.Status != ApprovalStatus.Pending &&
                        (r.StatusUpdatedAtUtc > cursorUtc ||
                         (r.StatusUpdatedAtUtc == cursorUtc && r.Id.CompareTo(cursorApprovalId) > 0)))
            .OrderBy(r => r.StatusUpdatedAtUtc)
            .ThenBy(r => r.Id)
            .Take(Math.Max(1, batchSize))
            .ToArrayAsync(cancellationToken);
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
