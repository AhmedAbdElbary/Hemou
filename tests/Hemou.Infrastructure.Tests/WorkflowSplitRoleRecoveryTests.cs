using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Workflow;
using Hemou.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class WorkflowSplitRoleRecoveryTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RoleWorker_StartupRecovery_LeavesFreshDispatchPendingUntouched_AndRecoversStaleDispatchPending()
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var runner = new StubWorkflowRunner();
        var broadcaster = new RecordingApprovalEventBroadcaster();

        var freshApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddSeconds(-10));
        var staleApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddSeconds(-125));
        await approvalRepo.AddAsync(freshApproval);
        await approvalRepo.AddAsync(staleApproval);

        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster);
        var service = new WorkflowStartupRecoveryHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<WorkflowStartupRecoveryHostedService>.Instance,
            Options.Create(new RuntimeOptions { Role = RuntimeRole.Worker }),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            new FixedTimeProvider(BaseTime));

        await service.StartAsync(CancellationToken.None);

        var reloadedFresh = await approvalRepo.GetByIdAsync(freshApproval.Id);
        var reloadedStale = await approvalRepo.GetByIdAsync(staleApproval.Id);

        Assert.NotNull(reloadedFresh);
        Assert.Equal(ApprovalStatus.DispatchPending, reloadedFresh.Status);

        Assert.NotNull(reloadedStale);
        Assert.Equal(ApprovalStatus.AwaitingReauthorization, reloadedStale.Status);
        Assert.Single(broadcaster.Events);
        Assert.Equal(staleApproval.Id.Value, broadcaster.Events[0].ApprovalId);
    }

    [Fact]
    public async Task RoleAll_StartupRecovery_ImmediatelyRecoversFreshDispatchPending()
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var runner = new StubWorkflowRunner();
        var broadcaster = new RecordingApprovalEventBroadcaster();

        var freshApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddSeconds(-5));
        await approvalRepo.AddAsync(freshApproval);

        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster);
        var service = new WorkflowStartupRecoveryHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<WorkflowStartupRecoveryHostedService>.Instance,
            Options.Create(new RuntimeOptions { Role = RuntimeRole.All }),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            new FixedTimeProvider(BaseTime));

        await service.StartAsync(CancellationToken.None);

        var reloaded = await approvalRepo.GetByIdAsync(freshApproval.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(ApprovalStatus.AwaitingReauthorization, reloaded.Status);
        Assert.Single(broadcaster.Events);
    }

    [Theory]
    [InlineData(RuntimeRole.Worker)]
    [InlineData(RuntimeRole.All)]
    public async Task ApprovalExpirySweep_RecoversStaleDispatchPending_AndFinalizesStrandedExecutedRuns_WithoutRestart(
        RuntimeRole role)
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var runner = new StubWorkflowRunner();
        var broadcaster = new RecordingApprovalEventBroadcaster();

        var freshApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddSeconds(-10));
        var staleApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddSeconds(-125));
        await approvalRepo.AddAsync(freshApproval);
        await approvalRepo.AddAsync(staleApproval);

        var alreadyCompletedRun = WorkflowRun.Start(
            Guid.NewGuid(),
            new Principal(PrincipalKind.User, "engineer-1"),
            [],
            BaseTime.AddMinutes(-20));
        alreadyCompletedRun.Complete(new SerializedAgentState("""{"done":true}"""), BaseTime.AddMinutes(-19));
        var completedApproval = CreateExecutedApproval(alreadyCompletedRun.Id, executedAt: BaseTime.AddMinutes(-19));
        await runRepo.AddAsync(alreadyCompletedRun);
        await approvalRepo.AddAsync(completedApproval);

        var strandedRun = WorkflowRun.Start(
            Guid.NewGuid(),
            new Principal(PrincipalKind.User, "engineer-1"),
            [],
            BaseTime.AddMinutes(-10));
        var executedApproval = CreateExecutedApproval(strandedRun.Id, executedAt: BaseTime.AddMinutes(-5));
        strandedRun.PauseForApproval(
            executedApproval.Id,
            executedApproval.ToolName,
            executedApproval.TargetResource,
            new SerializedAgentState("""{"checkpointId":"cp-1"}"""),
            BaseTime.AddMinutes(-9));
        await runRepo.AddAsync(strandedRun);
        await approvalRepo.AddAsync(executedApproval);

        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster, role);
        var sweepService = new ApprovalExpirySweepService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            NullLogger<ApprovalExpirySweepService>.Instance,
            new FixedTimeProvider(BaseTime));

        var expiredCount = await sweepService.SweepOnceAsync(CancellationToken.None);

        Assert.Equal(0, expiredCount);
        Assert.Equal(1, runRepo.GetByIdCallCount);

        var reloadedFresh = await approvalRepo.GetByIdAsync(freshApproval.Id);
        var reloadedStale = await approvalRepo.GetByIdAsync(staleApproval.Id);
        var reloadedRun = await runRepo.GetByIdAsync(strandedRun.Id);

        Assert.NotNull(reloadedFresh);
        Assert.Equal(ApprovalStatus.DispatchPending, reloadedFresh.Status);

        Assert.NotNull(reloadedStale);
        Assert.Equal(ApprovalStatus.AwaitingReauthorization, reloadedStale.Status);
        Assert.Single(broadcaster.Events);
        Assert.Equal(staleApproval.Id.Value, broadcaster.Events[0].ApprovalId);

        Assert.NotNull(reloadedRun);
        Assert.Equal(WorkflowStatus.Completed, reloadedRun.Status);
        Assert.Equal(1, runner.ResumeCallCount);
    }

    [Fact]
    public async Task FinalizeStrandedRuns_SkipsInvalidCheckpointAndConcurrencyConflict_AndCompletesHealthyRun()
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var broadcaster = new RecordingApprovalEventBroadcaster();

        var badCheckpointRun = CreatePausedRun(BaseTime.AddMinutes(-30));
        var conflictRun = CreatePausedRun(BaseTime.AddMinutes(-20));
        var healthyRun = CreatePausedRun(BaseTime.AddMinutes(-10));

        await runRepo.AddAsync(badCheckpointRun);
        await runRepo.AddAsync(conflictRun);
        await runRepo.AddAsync(healthyRun);

        await approvalRepo.AddAsync(CreateExecutedApproval(badCheckpointRun.Id, BaseTime.AddMinutes(-29)));
        await approvalRepo.AddAsync(CreateExecutedApproval(conflictRun.Id, BaseTime.AddMinutes(-19)));
        await approvalRepo.AddAsync(CreateExecutedApproval(healthyRun.Id, BaseTime.AddMinutes(-9)));

        runRepo.FailUpdateWithConflictFor.Add(conflictRun.Id);
        var runner = new StubWorkflowRunner();
        runner.FailResumeFor.Add(badCheckpointRun.Id);

        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster, RuntimeRole.Worker);
        var sweepService = new ApprovalExpirySweepService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            NullLogger<ApprovalExpirySweepService>.Instance,
            new FixedTimeProvider(BaseTime));

        await sweepService.SweepOnceAsync(CancellationToken.None);

        Assert.Equal(WorkflowStatus.WaitingForApproval, (await runRepo.GetByIdAsync(badCheckpointRun.Id))!.Status);
        Assert.Equal(WorkflowStatus.Completed, (await runRepo.GetByIdAsync(healthyRun.Id))!.Status);
        Assert.Equal(2, runner.ResumeCallCount);
    }

    [Fact]
    public async Task Recovery_SkipsStaleDispatchPending_WhenActiveDispatchHoldsLease()
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var runner = new StubWorkflowRunner();
        var broadcaster = new RecordingApprovalEventBroadcaster();

        var activeButSlowApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddMinutes(-10));
        var abandonedApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddMinutes(-10));
        await approvalRepo.AddAsync(activeButSlowApproval);
        await approvalRepo.AddAsync(abandonedApproval);

        var leaseProvider = new FakeApprovalDispatchLeaseProvider([activeButSlowApproval.Id]);
        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster, RuntimeRole.Worker, leaseProvider);
        var sweepService = new ApprovalExpirySweepService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            NullLogger<ApprovalExpirySweepService>.Instance,
            new FixedTimeProvider(BaseTime));

        await sweepService.SweepOnceAsync(CancellationToken.None);

        var reloadedActive = await approvalRepo.GetByIdAsync(activeButSlowApproval.Id);
        var reloadedAbandoned = await approvalRepo.GetByIdAsync(abandonedApproval.Id);

        Assert.NotNull(reloadedActive);
        Assert.Equal(ApprovalStatus.DispatchPending, reloadedActive.Status);

        Assert.NotNull(reloadedAbandoned);
        Assert.Equal(ApprovalStatus.AwaitingReauthorization, reloadedAbandoned.Status);
        Assert.Single(broadcaster.Events);
        Assert.Equal(abandonedApproval.Id.Value, broadcaster.Events[0].ApprovalId);
    }

    [Fact]
    public async Task Recovery_StopsDispatchPendingPassEarly_WhenCapacityExhausted()
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var runner = new StubWorkflowRunner();
        var broadcaster = new RecordingApprovalEventBroadcaster();

        for (var i = 0; i < 5; i++)
            await approvalRepo.AddAsync(CreateDispatchPendingApproval(claimedAt: BaseTime.AddMinutes(-10 - i)));

        var strandedRun = CreatePausedRun(BaseTime.AddMinutes(-20));
        await runRepo.AddAsync(strandedRun);
        await approvalRepo.AddAsync(CreateExecutedApproval(strandedRun.Id, BaseTime.AddMinutes(-15)));

        var leaseProvider = new CountingCapacityExhaustedLeaseProvider();
        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster, RuntimeRole.Worker, leaseProvider);
        var sweepService = new ApprovalExpirySweepService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            NullLogger<ApprovalExpirySweepService>.Instance,
            new FixedTimeProvider(BaseTime));

        await sweepService.SweepOnceAsync(CancellationToken.None);

        // Must stop on the very first CapacityExhausted rather than paying acquire-timeout for all 5 rows
        Assert.Equal(1, leaseProvider.AcquireCalls);
        // Stranded-run finalization still executes promptly afterward
        Assert.Equal(WorkflowStatus.Completed, (await runRepo.GetByIdAsync(strandedRun.Id))!.Status);
    }

    [Fact]
    public async Task InMemoryApprovalEventBroadcaster_DisconnectsLaggingSubscriber_WhenChannelFills()
    {
        var broadcaster = new InMemoryApprovalEventBroadcaster(subscriberChannelCapacity: 2);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var enumerator = broadcaster.SubscribeAsync(null, cts.Token).GetAsyncEnumerator(cts.Token);
        var firstRead = enumerator.MoveNextAsync();

        var e1 = new ApprovalStatusChangedEvent("evt:1", Guid.NewGuid(), Guid.NewGuid(), "create_change_request", "P-1", "Pending", "user:eng", [], BaseTime);
        var e2 = new ApprovalStatusChangedEvent("evt:2", Guid.NewGuid(), Guid.NewGuid(), "create_change_request", "P-2", "Expired", "user:eng", [], BaseTime);
        var e3 = new ApprovalStatusChangedEvent("evt:3", Guid.NewGuid(), Guid.NewGuid(), "create_change_request", "P-3", "Executed", "user:eng", [], BaseTime);
        var e4 = new ApprovalStatusChangedEvent("evt:4", Guid.NewGuid(), Guid.NewGuid(), "create_change_request", "P-4", "Failed", "user:eng", [], BaseTime);

        broadcaster.Publish(e1);
        Assert.True(await firstRead);
        Assert.Equal("evt:1", enumerator.Current.EventId);

        // Fill the 2-slot buffer without reading, then overflow with e4 -> channel closes cleanly
        broadcaster.Publish(e2);
        broadcaster.Publish(e3);
        broadcaster.Publish(e4);

        var drained = new List<string>();
        while (await enumerator.MoveNextAsync())
            drained.Add(enumerator.Current.EventId);

        Assert.Equal(["evt:2", "evt:3"], drained);
        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task InMemoryApprovalEventBroadcaster_EmitsResyncRequired_WhenLastEventIdIsUnknownOrEvicted()
    {
        var broadcaster = new InMemoryApprovalEventBroadcaster();
        broadcaster.Publish(new ApprovalStatusChangedEvent("known:1", Guid.NewGuid(), Guid.NewGuid(), "create_change_request", "P-1", "Executed", "user:eng", [], BaseTime));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var enumerator = broadcaster.SubscribeAsync("unknown-or-evicted:99", cts.Token).GetAsyncEnumerator(cts.Token);

        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal("ResyncRequired", enumerator.Current.Status);
        Assert.Equal(Guid.Empty, enumerator.Current.ApprovalId);
        Assert.StartsWith("resync:", enumerator.Current.EventId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recovery_SkipsApprovalAndDoesNotPause_WhenLeaseOwnershipLostBeforeCommit()
    {
        var approvalRepo = new InMemoryApprovalRequestRepository();
        var runRepo = new InMemoryWorkflowRunRepository(approvalRepo);
        var runner = new StubWorkflowRunner();
        var broadcaster = new RecordingApprovalEventBroadcaster();

        var staleApproval = CreateDispatchPendingApproval(claimedAt: BaseTime.AddMinutes(-10));
        await approvalRepo.AddAsync(staleApproval);

        var leaseProvider = new LosingOnSecondVerifyLeaseProvider();
        using var provider = BuildProvider(approvalRepo, runRepo, runner, broadcaster, RuntimeRole.Worker, leaseProvider);
        var sweepService = new ApprovalExpirySweepService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkflowsOptions { StaleDispatchTimeoutSeconds = 120 }),
            NullLogger<ApprovalExpirySweepService>.Instance,
            new FixedTimeProvider(BaseTime));

        await sweepService.SweepOnceAsync(CancellationToken.None);

        var reloaded = await approvalRepo.GetByIdAsync(staleApproval.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(ApprovalStatus.DispatchPending, reloaded.Status);
        Assert.Empty(broadcaster.Events);
    }

    private static ServiceProvider BuildProvider(
        IApprovalRequestRepository approvalRepo,
        IWorkflowRunRepository runRepo,
        IWorkflowRunner runner,
        IApprovalEventBroadcaster broadcaster,
        RuntimeRole role = RuntimeRole.Worker,
        IApprovalDispatchLeaseProvider? leaseProvider = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(new RuntimeOptions { Role = role }));
        services.AddSingleton(approvalRepo);
        services.AddSingleton(runRepo);
        services.AddSingleton(runner);
        services.AddSingleton(broadcaster);
        if (leaseProvider is not null)
            services.AddSingleton(leaseProvider);
        return services.BuildServiceProvider();
    }

    private static ApprovalRequest CreateDispatchPendingApproval(DateTimeOffset claimedAt)
    {
        var createdAt = claimedAt.AddMinutes(-1);
        var approval = ApprovalRequest.Create(
            WorkflowRunId.New(),
            "create_change_request",
            "P-101",
            new ActionDiff("{}", """{"assetTag":"P-101"}""", """{"assetTag":"P-101"}""", null),
            [],
            new Principal(PrincipalKind.User, "engineer-1"),
            IdempotencyKey.New(),
            new string('a', 64),
            createdAt.AddHours(1),
            createdAt);

        approval.ClaimForExecution(
            new Principal(PrincipalKind.User, "approver-1"),
            currentTargetVersionETag: null,
            enforceSeparationOfDuties: true,
            decisionNote: "Approved",
            utcNow: claimedAt);

        return approval;
    }

    private static ApprovalRequest CreateExecutedApproval(WorkflowRunId runId, DateTimeOffset executedAt)
    {
        var createdAt = executedAt.AddMinutes(-5);
        var approval = ApprovalRequest.Create(
            runId,
            "create_change_request",
            "P-101",
            new ActionDiff("{}", """{"assetTag":"P-101"}""", """{"assetTag":"P-101"}""", null),
            [],
            new Principal(PrincipalKind.User, "engineer-1"),
            IdempotencyKey.New(),
            new string('b', 64),
            createdAt.AddHours(1),
            createdAt);

        var approver = new Principal(PrincipalKind.User, "approver-1");
        approval.ClaimForExecution(
            approver,
            currentTargetVersionETag: null,
            enforceSeparationOfDuties: true,
            decisionNote: "Approved",
            utcNow: executedAt.AddSeconds(-5));
        approval.MarkDispatchAttempted(executedAt.AddSeconds(-3));
        approval.MarkExecuted(approver, executedAt);
        return approval;
    }

    private static WorkflowRun CreatePausedRun(DateTimeOffset startedAt)
    {
        var run = WorkflowRun.Start(
            Guid.NewGuid(),
            new Principal(PrincipalKind.User, "engineer-1"),
            [],
            startedAt);
        run.PauseForApproval(
            ApprovalId.New(),
            "create_change_request",
            "P-101",
            new SerializedAgentState("""{"checkpointId":"cp-1"}"""),
            startedAt.AddSeconds(5));
        return run;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class InMemoryApprovalRequestRepository : IApprovalRequestRepository
    {
        private readonly Dictionary<ApprovalId, ApprovalRequest> _store = [];

        public Task<ApprovalRequest?> GetByIdAsync(ApprovalId id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.GetValueOrDefault(id));

        public Task<IReadOnlyList<ApprovalRequest>> ListByStatusAsync(
            ApprovalStatus status,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>(_store.Values.Where(a => a.Status == status).ToArray());

        public Task<IReadOnlyList<ApprovalRequest>> ListTransitionedSinceAsync(
            DateTimeOffset cursorUtc,
            Guid cursorId,
            int batchSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>(
                _store.Values
                    .Where(a => a.Status != ApprovalStatus.Pending &&
                                (a.StatusUpdatedAtUtc > cursorUtc ||
                                 (a.StatusUpdatedAtUtc == cursorUtc && a.Id.Value.CompareTo(cursorId) > 0)))
                    .OrderBy(a => a.StatusUpdatedAtUtc)
                    .ThenBy(a => a.Id.Value)
                    .Take(Math.Max(1, batchSize))
                    .ToArray());

        public Task AddAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
        {
            _store[request.Id] = request;
            return Task.CompletedTask;
        }

        public Task<bool> TryClaimAsync(
            ApprovalRequest request,
            int expectedRowVersion,
            CancellationToken cancellationToken = default)
        {
            _store[request.Id] = request;
            return Task.FromResult(true);
        }

        public Task UpdateAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
        {
            _store[request.Id] = request;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryWorkflowRunRepository(
        InMemoryApprovalRequestRepository approvalRepo) : IWorkflowRunRepository
    {
        private readonly Dictionary<WorkflowRunId, WorkflowRun> _store = [];

        public int GetByIdCallCount { get; private set; }

        public HashSet<WorkflowRunId> FailUpdateWithConflictFor { get; } = [];

        public Task<WorkflowRun?> GetByIdAsync(WorkflowRunId id, CancellationToken cancellationToken = default)
        {
            GetByIdCallCount++;
            return Task.FromResult(_store.GetValueOrDefault(id));
        }

        public async Task<IReadOnlyList<WorkflowRunId>> ListStrandedRunIdsForExecutedApprovalsAsync(
            int batchSize,
            IReadOnlyCollection<WorkflowRunId>? excludeRunIds = null,
            CancellationToken cancellationToken = default)
        {
            var executedRunIds = (await approvalRepo.ListByStatusAsync(ApprovalStatus.Executed, cancellationToken))
                .Select(a => a.WorkflowRunId)
                .ToHashSet();

            return _store.Values
                .Where(r =>
                    (r.Status == WorkflowStatus.WaitingForApproval || r.Status == WorkflowStatus.Running) &&
                    executedRunIds.Contains(r.Id) &&
                    (excludeRunIds is null || !excludeRunIds.Contains(r.Id)))
                .OrderBy(r => r.UpdatedAtUtc)
                .Select(r => r.Id)
                .Take(Math.Max(1, batchSize))
                .ToArray();
        }

        public Task AddAsync(WorkflowRun run, CancellationToken cancellationToken = default)
        {
            _store[run.Id] = run;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(WorkflowRun run, CancellationToken cancellationToken = default)
        {
            if (FailUpdateWithConflictFor.Contains(run.Id))
                throw new ConcurrencyConflictException("Simulated concurrent update.");

            _store[run.Id] = run;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeApprovalDispatchLeaseProvider(
        IEnumerable<ApprovalId> lockedIds) : IApprovalDispatchLeaseProvider
    {
        private readonly HashSet<ApprovalId> _locked = lockedIds.ToHashSet();

        public Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
            ApprovalId approvalId,
            CancellationToken cancellationToken = default)
        {
            if (_locked.Contains(approvalId))
                return Task.FromResult(ApprovalDispatchLeaseAcquisitionResult.AlreadyDispatched());

            return Task.FromResult(ApprovalDispatchLeaseAcquisitionResult.Acquired(new NoOpDispatchLease()));
        }

        private sealed class NoOpDispatchLease : IApprovalDispatchLease
        {
            public CancellationToken LeaseLostToken => CancellationToken.None;

            public Task<bool> VerifyStillHeldAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(true);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class CountingCapacityExhaustedLeaseProvider : IApprovalDispatchLeaseProvider
    {
        public int AcquireCalls { get; private set; }

        public Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
            ApprovalId approvalId,
            CancellationToken cancellationToken = default)
        {
            AcquireCalls++;
            return Task.FromResult(ApprovalDispatchLeaseAcquisitionResult.CapacityExhausted());
        }
    }

    private sealed class LosingOnSecondVerifyLeaseProvider : IApprovalDispatchLeaseProvider
    {
        public Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
            ApprovalId approvalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ApprovalDispatchLeaseAcquisitionResult.Acquired(new LosingOnSecondVerifyLease()));

        private sealed class LosingOnSecondVerifyLease : IApprovalDispatchLease
        {
            private int _verifyCalls;

            public CancellationToken LeaseLostToken => CancellationToken.None;

            public Task<bool> VerifyStillHeldAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(Interlocked.Increment(ref _verifyCalls) == 1);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class StubWorkflowRunner : IWorkflowRunner
    {
        public int ResumeCallCount { get; private set; }

        public HashSet<WorkflowRunId> FailResumeFor { get; } = [];

        public Task<WorkflowCheckpointResult> RunDraftStepAndCheckpointAsync(
            WorkflowRunId workflowRunId,
            string toolName,
            string targetResource,
            string validatedArgsJson,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SerializedAgentState> ResumeAndCompleteAsync(
            WorkflowRun run,
            string executionResultJson,
            CancellationToken cancellationToken = default)
        {
            if (FailResumeFor.Contains(run.Id))
                throw new InvalidOperationException("Simulated corrupt workflow checkpoint.");

            ResumeCallCount++;
            return Task.FromResult(new SerializedAgentState("""{"completed":true}"""));
        }
    }

    private sealed class RecordingApprovalEventBroadcaster : IApprovalEventBroadcaster
    {
        public List<ApprovalStatusChangedEvent> Events { get; } = [];

        public void Publish(ApprovalStatusChangedEvent statusEvent) => Events.Add(statusEvent);

        public IAsyncEnumerable<ApprovalStatusChangedEvent> SubscribeAsync(
            string? lastEventId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
