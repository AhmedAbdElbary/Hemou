using Hemou.Domain.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class WorkflowRunTests
{
    private static readonly Principal Requester = new(PrincipalKind.User, "engineer-1");
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Start_InitializesRunningWorkflow_WithDistinctDocumentIds()
    {
        var docId = Guid.NewGuid();
        var run = WorkflowRun.Start(Guid.NewGuid(), Requester, [docId, docId, Guid.Empty], Now);

        Assert.Equal(WorkflowStatus.Running, run.Status);
        Assert.Single(run.InvolvedDocumentIds);
        Assert.Equal(docId, run.InvolvedDocumentIds[0]);
        Assert.Equal(1, run.RowVersion);
    }

    [Fact]
    public void AddStep_EnforcesMaxStepsPerRun()
    {
        var run = WorkflowRun.Start(Guid.NewGuid(), Requester, null, Now);
        run.AddStep("draft", "{}", maxStepsPerRun: 2, Now.AddSeconds(1));
        run.AddStep("validate", "{}", maxStepsPerRun: 2, Now.AddSeconds(2));

        Assert.Throws<InvalidOperationException>(() =>
            run.AddStep("extra", "{}", maxStepsPerRun: 2, Now.AddSeconds(3)));
    }

    [Fact]
    public void PauseForApproval_AndResume_TransitionsStatusAndRaisesEvent()
    {
        var run = WorkflowRun.Start(Guid.NewGuid(), Requester, null, Now);
        var approvalId = ApprovalId.New();
        var checkpoint = new SerializedAgentState("""{"step":"awaiting_approval"}""");

        run.PauseForApproval(approvalId, "create_change_request", "CR-NEW", checkpoint, Now.AddSeconds(5));

        Assert.Equal(WorkflowStatus.WaitingForApproval, run.Status);
        var evt = Assert.Single(run.DomainEvents.OfType<WorkflowPausedForApproval>());
        Assert.Equal(approvalId, evt.ApprovalId);

        run.Resume(Now.AddSeconds(10));
        Assert.Equal(WorkflowStatus.Running, run.Status);
        Assert.Single(run.DomainEvents.OfType<WorkflowResumed>());
    }

    [Theory]
    [InlineData(WorkflowStatus.Completed)]
    [InlineData(WorkflowStatus.Failed)]
    [InlineData(WorkflowStatus.Cancelled)]
    public void TerminalStates_CannotResumeOrAddSteps(WorkflowStatus terminalStatus)
    {
        var run = WorkflowRun.Start(Guid.NewGuid(), Requester, null, Now);
        switch (terminalStatus)
        {
            case WorkflowStatus.Completed:
                run.Complete(null, Now.AddSeconds(1));
                break;
            case WorkflowStatus.Failed:
                run.Fail(Now.AddSeconds(1));
                break;
            case WorkflowStatus.Cancelled:
                run.Cancel(Now.AddSeconds(1));
                break;
        }

        Assert.Throws<InvalidOperationException>(() => run.Resume(Now.AddSeconds(2)));
        Assert.Throws<InvalidOperationException>(() => run.AddStep("late", "{}", 10, Now.AddSeconds(2)));
        Assert.Throws<InvalidOperationException>(() => run.Cancel(Now.AddSeconds(2)));
    }

    [Theory]
    [InlineData("""{"access_token":"secret"}""")]
    [InlineData("""{"accessToken":"secret"}""")]
    [InlineData("""{"AccessToken":"secret"}""")]
    [InlineData("""{"access\u005Ftoken":"secret"}""")]
    [InlineData("""{"nested":{"items":[{"client-secret":"secret"}]}}""")]
    [InlineData("""{"refresh_token":"secret"}""")]
    [InlineData("""{"header":"Bearer abcdef"}""")]
    [InlineData("""{"nested":{"jwt":"eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ1c2VyLTEifQ.c2lnbmF0dXJl"}}""")]
    public void SerializedAgentState_RejectsBearerOrRefreshTokenPatterns(string unsafeJson)
    {
        Assert.Throws<InvalidOperationException>(() => new SerializedAgentState(unsafeJson));
    }
}
