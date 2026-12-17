using Hemou.Domain.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class ApprovalRequestTests
{
    private static readonly Principal Requester = new(PrincipalKind.User, "engineer-1");
    private static readonly Principal Approver = new(PrincipalKind.User, "approver-1");
    private static readonly Principal OtherApprover = new(PrincipalKind.User, "approver-2");
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string ValidHash = new('a', 64);
    private static readonly string UpdatedHash = new('b', 64);

    private static ApprovalRequest CreatePending(string? etag = "\"v1\"") =>
        ApprovalRequest.Create(
            WorkflowRunId.New(),
            "update_work_order",
            "WO-1001",
            new ActionDiff("""{"priority":"High"}""", """{"priority":"Critical"}""", """{"id":"WO-1001","priority":"Critical"}""", etag),
            [Guid.NewGuid()],
            Requester,
            IdempotencyKey.New(),
            ValidHash,
            Now.AddHours(1),
            Now);

    [Fact]
    public void ClaimAndExecute_TransitionsPendingToDispatchPendingToExecuted_AndBlocksSecondExecution()
    {
        var req = CreatePending("\"v1\"");

        req.ClaimForExecution(Approver, "\"v1\"", enforceSeparationOfDuties: true, "Looks good", Now.AddMinutes(5));
        Assert.Equal(ApprovalStatus.DispatchPending, req.Status);
        Assert.Equal(Approver, req.ApproverPrincipal);
        Assert.NotNull(req.ExecutionIntentRecordedAtUtc);
        Assert.Single(req.DomainEvents.OfType<ApprovalGranted>());

        // Cannot claim twice
        Assert.Throws<InvalidOperationException>(() =>
            req.ClaimForExecution(OtherApprover, "\"v1\"", true, null, Now.AddMinutes(6)));

        req.MarkExecuted(Approver, Now.AddMinutes(7));
        Assert.Equal(ApprovalStatus.Executed, req.Status);
        Assert.Equal(Approver, req.ExecutorPrincipal);
        Assert.Single(req.DomainEvents.OfType<WriteToolExecuted>());

        // Cannot execute twice or claim after executed
        Assert.Throws<InvalidOperationException>(() => req.MarkExecuted(Approver, Now.AddMinutes(8)));
        Assert.Throws<InvalidOperationException>(() =>
            req.ClaimForExecution(OtherApprover, "\"v1\"", true, null, Now.AddMinutes(8)));
    }

    [Fact]
    public void SeparationOfDuties_BlocksSelfApprovalWhenEnabled_AllowsWhenDisabled()
    {
        var reqStrict = CreatePending();
        Assert.Throws<InvalidOperationException>(() =>
            reqStrict.ClaimForExecution(Requester, "\"v1\"", enforceSeparationOfDuties: true, null, Now.AddMinutes(1)));
        Assert.Throws<InvalidOperationException>(() =>
            reqStrict.Reject(Requester, enforceSeparationOfDuties: true, "no", Now.AddMinutes(1)));

        var reqRelaxed = CreatePending();
        reqRelaxed.ClaimForExecution(Requester, "\"v1\"", enforceSeparationOfDuties: false, null, Now.AddMinutes(1));
        Assert.Equal(ApprovalStatus.DispatchPending, reqRelaxed.Status);
    }

    [Fact]
    public void ExpiredRequest_CannotBeClaimedOrRejected_AndCanBeMarkedExpired()
    {
        var req = CreatePending();
        var afterExpiry = Now.AddHours(2);

        Assert.Throws<InvalidOperationException>(() =>
            req.ClaimForExecution(Approver, "\"v1\"", true, null, afterExpiry));
        Assert.Throws<InvalidOperationException>(() =>
            req.Reject(Approver, true, "too late", afterExpiry));

        req.MarkExpired(afterExpiry);
        Assert.Equal(ApprovalStatus.Expired, req.Status);
        Assert.Single(req.DomainEvents.OfType<ApprovalExpired>());
        Assert.Throws<InvalidOperationException>(() => req.MarkExecuted(Approver, afterExpiry));
    }

    [Fact]
    public void MarkExpired_And_ResumeFromReauthorization_EnforceNoFirstDispatchAfterExpiry_AllowReconciliation()
    {
        // 1. Dispatched DispatchPending cannot expire
        var reqDispatchedPending = CreatePending();
        reqDispatchedPending.ClaimForExecution(Approver, "\"v1\"", true, null, Now.AddMinutes(5));
        reqDispatchedPending.MarkDispatchAttempted(Now.AddMinutes(5));
        Assert.Throws<InvalidOperationException>(() => reqDispatchedPending.MarkExpired(Now.AddHours(2)));

        // 2. Never-dispatched AwaitingReauthorization CANNOT resume at/after ExpiresAtUtc, CAN expire
        var reqDispatch = CreatePending();
        reqDispatch.ClaimForExecution(Approver, "\"v1\"", true, null, Now.AddMinutes(5));
        reqDispatch.PauseForReauthorization("Crashed before dispatch", Now.AddMinutes(6));
        Assert.Throws<InvalidOperationException>(() =>
            reqDispatch.ResumeFromReauthorization(OtherApprover, true, Now.AddHours(1))); // exact boundary
        Assert.Throws<InvalidOperationException>(() =>
            reqDispatch.ResumeFromReauthorization(OtherApprover, true, Now.AddHours(2))); // past expiry

        reqDispatch.MarkExpired(Now.AddHours(1));
        Assert.Equal(ApprovalStatus.Expired, reqDispatch.Status);

        // 3. Already-dispatched AwaitingReauthorization CAN resume after ExpiresAtUtc for outcome reconciliation, CANNOT expire
        var reqDispatched = CreatePending();
        reqDispatched.ClaimForExecution(Approver, "\"v1\"", true, null, Now.AddMinutes(5));
        reqDispatched.MarkDispatchAttempted(Now.AddMinutes(5));
        reqDispatched.PauseForReauthorization("Lost HTTP response", Now.AddMinutes(6));

        Assert.Throws<InvalidOperationException>(() => reqDispatched.MarkExpired(Now.AddHours(2)));
        reqDispatched.ResumeFromReauthorization(OtherApprover, true, Now.AddHours(2));
        Assert.Equal(ApprovalStatus.DispatchPending, reqDispatched.Status);
        reqDispatched.MarkDispatchAttempted(Now.AddHours(2));

        // 4. First MarkDispatchAttempted at/after ExpiresAtUtc throws
        var reqLateAttempt = CreatePending();
        reqLateAttempt.ClaimForExecution(Approver, "\"v1\"", true, null, Now.AddMinutes(5));
        Assert.Throws<InvalidOperationException>(() => reqLateAttempt.MarkDispatchAttempted(Now.AddHours(1)));
        reqLateAttempt.MarkExpired(Now.AddHours(1));
        Assert.Equal(ApprovalStatus.Expired, reqLateAttempt.Status);
    }

    [Fact]
    public void MarkFailed_RaisesApprovalExecutionFailed()
    {
        var req = CreatePending();
        req.ClaimForExecution(Approver, "\"v1\"", true, null, Now.AddMinutes(1));
        req.MarkFailed("Validation error", Now.AddMinutes(2));

        Assert.Equal(ApprovalStatus.Failed, req.Status);
        Assert.Single(req.DomainEvents.OfType<ApprovalExecutionFailed>());
    }

    [Fact]
    public void TargetDrift_BlocksDirectClaim_AndRequiresReconfirmationBeforeExecution()
    {
        var req = CreatePending("\"v1\"");

        // Drift detected at claim time
        Assert.Throws<InvalidOperationException>(() =>
            req.ClaimForExecution(Approver, "\"v2\"", true, null, Now.AddMinutes(2)));

        var regenerated = new ActionDiff(
            """{"priority":"Medium"}""",
            """{"priority":"Critical"}""",
            """{"id":"WO-1001","priority":"Critical"}""",
            "\"v2\"");

        req.RequireReconfirmation(regenerated, ValidHash, "Target version drifted to v2", null, Now.AddMinutes(3));
        Assert.Equal(ApprovalStatus.ReconfirmationRequired, req.Status);
        Assert.Single(req.DomainEvents.OfType<ApprovalReconfirmationRequired>());

        // Direct ClaimForExecution is blocked while in ReconfirmationRequired
        Assert.Throws<InvalidOperationException>(() =>
            req.ClaimForExecution(Approver, "\"v2\"", true, null, Now.AddMinutes(4)));

        // Explicit confirmation succeeds against matching v2 ETag
        req.ConfirmReconfirmation(Approver, "\"v2\"", true, "Confirmed after drift", Now.AddMinutes(5));
        Assert.Equal(ApprovalStatus.DispatchPending, req.Status);
    }

    [Fact]
    public void EditAndApprove_TransitionsToReconfirmationRequired_ThenExplicitConfirm()
    {
        var req = CreatePending(null);
        var editedDiff = new ActionDiff(
            "{}",
            """{"title":"Updated title"}""",
            """{"assetTag":"P-101","title":"Updated title"}""",
            null);

        req.RequireReconfirmation(editedDiff, UpdatedHash, "Edited by approver", """{"assetTag":"P-101","title":"Updated title"}""", Now.AddMinutes(2));
        Assert.Equal(ApprovalStatus.ReconfirmationRequired, req.Status);
        Assert.Equal(UpdatedHash, req.PayloadHash);
        Assert.NotNull(req.EditedArgsJson);

        req.ConfirmReconfirmation(Approver, null, true, "Confirmed edited args", Now.AddMinutes(3));
        Assert.Equal(ApprovalStatus.DispatchPending, req.Status);
    }

    [Fact]
    public void Reject_TransitionsToRejected_AndNeverExecutes()
    {
        var req = CreatePending();
        req.Reject(Approver, true, "Not needed", Now.AddMinutes(2));

        Assert.Equal(ApprovalStatus.Rejected, req.Status);
        Assert.Single(req.DomainEvents.OfType<ApprovalRejected>());
        Assert.Throws<InvalidOperationException>(() => req.MarkExecuted(Approver, Now.AddMinutes(3)));
        Assert.Throws<InvalidOperationException>(() => req.ClaimForExecution(OtherApprover, "\"v1\"", true, null, Now.AddMinutes(3)));
    }

    [Fact]
    public void Reauthorization_RoundTrip_PreservesIdempotencyKey_AndEnforcesSoD()
    {
        var req = CreatePending();
        var originalKey = req.IdempotencyKey;

        req.ClaimForExecution(Approver, "\"v1\"", true, null, Now.AddMinutes(2));
        req.PauseForReauthorization("Token expired before dispatch", Now.AddMinutes(3));
        Assert.Equal(ApprovalStatus.AwaitingReauthorization, req.Status);
        Assert.Single(req.DomainEvents.OfType<ApprovalPausedForReauthorization>());

        // SoD still enforced on resume
        Assert.Throws<InvalidOperationException>(() =>
            req.ResumeFromReauthorization(Requester, true, Now.AddMinutes(4)));

        req.ResumeFromReauthorization(OtherApprover, true, Now.AddMinutes(4));
        Assert.Equal(ApprovalStatus.DispatchPending, req.Status);
        Assert.Equal(originalKey, req.IdempotencyKey);

        req.MarkExecuted(OtherApprover, Now.AddMinutes(5));
        Assert.Equal(ApprovalStatus.Executed, req.Status);
        Assert.Equal(OtherApprover, req.ExecutorPrincipal);
    }
}
