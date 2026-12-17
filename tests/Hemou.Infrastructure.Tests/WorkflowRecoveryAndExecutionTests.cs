using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using Hemou.Application;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Identity;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.Workflow;
using Hemou.MockInternalApi;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class WorkflowRecoveryAndExecutionTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string Issuer = "https://hemou-test-idp.local/realms/hemou";
    private static readonly RSA TestRsa = RSA.Create(2048);
    private static readonly RsaSecurityKey TestKey = new(TestRsa) { KeyId = "wf-test-key" };

    private string _mockDbPath = null!;
    private WebApplicationFactory<MockInternalApiMarker> _mockFactory = null!;

    public Task InitializeAsync()
    {
        _mockDbPath = Path.Combine(Path.GetTempPath(), $"hemou-c4-mock-{Guid.NewGuid():N}.db");
        _mockFactory = CreateMockFactory(_mockDbPath);

        using var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), new MutableUserContext());
        sp.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _mockFactory.DisposeAsync();
        TryDelete(_mockDbPath);
        TryDelete($"{_mockDbPath}-wal");
        TryDelete($"{_mockDbPath}-shm");
    }

    [Fact]
    public async Task WriteToolExecutor_RejectsApprovalNotInDispatchPending()
    {
        using var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), new MutableUserContext());
        using var scope = sp.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<IWriteToolExecutor>();

        var pending = ApprovalRequest.Create(
            WorkflowRunId.New(),
            "create_change_request",
            "P-101",
            new ActionDiff("{}", """{"assetTag":"P-101","title":"T","summary":"S"}""", """{"assetTag":"P-101","title":"T","summary":"S"}""", null),
            [],
            new Principal(PrincipalKind.User, "engineer-1"),
            IdempotencyKey.New(),
            new string('a', 64),
            DateTimeOffset.UtcNow.AddHours(1),
            DateTimeOffset.UtcNow);

        var token = IssueToken("approver-1", "changerequests:write", TimeSpan.FromMinutes(10));
        var result = await executor.ExecuteApprovedAsync(pending, token);
        Assert.True(result.IsFailure);
        Assert.Equal("workflow.approval_not_dispatch_pending", result.Error.Code);
    }

    [Fact]
    public async Task StartWorkflow_PauseAndResumeAcrossHostRestart_ExecutesChangeRequest()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "assets:read workorders:read changerequests:read", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        Guid workflowRunId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var mediator1 = scope1.ServiceProvider.GetRequiredService<ISender>();
            var startResult = await mediator1.Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"SP-200 sec 4.2","summary":"Draft CR for SP-200"}""",
                []));

            Assert.True(startResult.IsSuccess, startResult.IsFailure ? startResult.Error.Message : "");
            Assert.Equal("Pending", startResult.Value.Status);
            approvalId = startResult.Value.Id;
            workflowRunId = startResult.Value.WorkflowRunId;
        }

        // Simulate API restart: new DI ServiceProvider over same Postgres DB
        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        using (var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx))
        {
            using var scope2 = sp2.CreateScope();
            var mediator2 = scope2.ServiceProvider.GetRequiredService<ISender>();
            var decideResult = await DecideLatestAsync(scope2.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Approved after restart");

            Assert.True(decideResult.IsSuccess, decideResult.IsFailure ? decideResult.Error.Message : "");
            Assert.Equal("Executed", decideResult.Value.Approval.Status);
            Assert.NotNull(decideResult.Value.ExecutionResponseJson);

            var runRepo = scope2.ServiceProvider.GetRequiredService<IWorkflowRunRepository>();
            var run = await runRepo.GetByIdAsync(WorkflowRunId.From(workflowRunId));
            Assert.NotNull(run);
            Assert.Equal(WorkflowStatus.Completed, run.Status);
            using var stateDoc = JsonDocument.Parse(run.SerializedAgentState.Json);
            Assert.False(string.IsNullOrWhiteSpace(stateDoc.RootElement.GetProperty("resumedCheckpointId").GetString()));
            Assert.StartsWith("completed:", stateDoc.RootElement.GetProperty("completionOutput").GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CrashAfterRemoteMutation_RecoversToAwaitingReauthorization_AndReplaysIdempotently()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        var approverToken = IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10));
        approverCtx.Set("approver-1", [HemouRole.Approver], approverToken);

        Guid approvalId;
        string idempotencyKey;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Crash recovery CR","summary":"Testing crash after remote mutation"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            idempotencyKey = start.Value.IdempotencyKey;
        }

        // Simulate: local DB claimed DispatchPending AND remote Mock API already committed the CR, then API crashed before local MarkExecuted
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'DispatchPending',
                    approver_principal = 'user:approver-1',
                    decided_at = now(),
                    execution_intent_recorded_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        using var mockClient = _mockFactory.CreateClient();
        mockClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", approverToken);
        using var remoteReq = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
        {
            Content = new StringContent("""{"assetTag":"P-101","title":"Crash recovery CR","summary":"Testing crash after remote mutation","requestedBy":"engineer-1"}""", System.Text.Encoding.UTF8, "application/json")
        };
        remoteReq.Headers.Add("Idempotency-Key", idempotencyKey);
        using var remoteResp = await mockClient.SendAsync(remoteReq);
        Assert.Equal(HttpStatusCode.Created, remoteResp.StatusCode);
        var originalCrJson = await remoteResp.Content.ReadAsStringAsync();

        // Simulate API restart + startup recovery hosted service + Mock restart over same SQLite DB
        await _mockFactory.DisposeAsync();
        _mockFactory = CreateMockFactory(_mockDbPath);

        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx);
        var recovery = sp2.GetRequiredService<Microsoft.Extensions.Hosting.IHostedService>();
        // Run all hosted services (specifically WorkflowStartupRecoveryHostedService)
        foreach (var svc in sp2.GetServices<Microsoft.Extensions.Hosting.IHostedService>())
        {
            if (svc is WorkflowStartupRecoveryHostedService)
                await svc.StartAsync(CancellationToken.None);
        }

        using (var scope2 = sp2.CreateScope())
        {
            var repo = scope2.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            var recovered = await repo.GetByIdAsync(ApprovalId.From(approvalId));
            Assert.NotNull(recovered);
            Assert.Equal(ApprovalStatus.AwaitingReauthorization, recovered.Status);

            var reauthResult = await ReauthorizeLatestAsync(scope2.ServiceProvider, approvalId);

            Assert.True(reauthResult.IsSuccess, reauthResult.IsFailure ? reauthResult.Error.Message : "");
            Assert.Equal("Executed", reauthResult.Value.Approval.Status);
            Assert.Equal(originalCrJson, reauthResult.Value.ExecutionResponseJson);

            // Assert exactly 1 CR in Mock API (no duplicate created on replay)
            using var verifyClient = _mockFactory.CreateClient();
            verifyClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", approverToken);
            Assert.Equal(HttpStatusCode.OK, (await verifyClient.GetAsync("/change-requests/CR-503")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await verifyClient.GetAsync("/change-requests/CR-504")).StatusCode);
        }
    }

    [Fact]
    public async Task LostHttpResponse_TransitionsToAwaitingReauthorization_AndReauthReplaysOriginal()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Lost response CR","summary":"Simulate dropped HTTP response"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        // Handler that forwards to Mock API (mutating it) and then throws HttpRequestException to simulate lost response
        var dropResponseClient = new HttpClient(new DropResponseHandler(_mockFactory.Server.CreateHandler()))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using (var spDrop = BuildAppServices(dropResponseClient, approverCtx))
        {
            using var scopeDrop = spDrop.CreateScope();
            var decide = await DecideLatestAsync(scopeDrop.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);

            Assert.True(decide.IsSuccess);
            Assert.True(decide.Value.ReauthorizationRequired);
            Assert.Equal("AwaitingReauthorization", decide.Value.Approval.Status);
        }

        using (var spNormal = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx))
        {
            using var scopeNormal = spNormal.CreateScope();
            var reauth = await ReauthorizeLatestAsync(scopeNormal.ServiceProvider, approvalId);

            Assert.True(reauth.IsSuccess);
            Assert.Equal("Executed", reauth.Value.Approval.Status);
            Assert.NotNull(reauth.Value.ExecutionResponseJson);
        }
    }

    [Fact]
    public async Task ConcurrentDecisions_OnlyOneClaimsAndExecutes()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope = sp.CreateScope();
            var start = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Concurrent CR","summary":"Concurrency test"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        var approver1Ctx = new MutableUserContext();
        approver1Ctx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        var approver2Ctx = new MutableUserContext();
        approver2Ctx.Set("approver-2", [HemouRole.Approver], IssueToken("approver-2", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        using var spA = BuildAppServices(_mockFactory.CreateDefaultClient(), approver1Ctx);
        using var spB = BuildAppServices(_mockFactory.CreateDefaultClient(), approver2Ctx);

        var t1 = Task.Run(async () =>
        {
            using var s = spA.CreateScope();
            return await DecideLatestAsync(s.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
        });
        var t2 = Task.Run(async () =>
        {
            using var s = spB.CreateScope();
            return await DecideLatestAsync(s.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
        });

        var results = await Task.WhenAll(t1, t2);
        Assert.Single(results, r => r.IsSuccess);
        var failure = Assert.Single(results, r => r.IsFailure);
        Assert.Contains(failure.Error.Code, new[] { "workflow.dispatch_in_progress", "workflow.concurrent_claim_conflict", "workflow.invalid_state" });

        // Verify exactly 1 CR was created in Mock API (CR-503 created, CR-504 does not exist)
        using var verifyClient = _mockFactory.CreateClient();
        verifyClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer",
            IssueToken("approver-1", "changerequests:read", TimeSpan.FromMinutes(5)));
        Assert.Equal(HttpStatusCode.OK, (await verifyClient.GetAsync("/change-requests/CR-503")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await verifyClient.GetAsync("/change-requests/CR-504")).StatusCode);
    }

    [Fact]
    public async Task ClientTimeoutAndCallerAbort_TransitionsToAwaitingReauthorization_ThenReauthExecutesOnce()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Timeout CR","summary":"Testing timeout + caller abort"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        // HttpClient with short timeout + slow handler -> TaskCanceledException mapped to workflow.timeout,
        // even when caller CancellationToken is already cancelled post-claim.
        using var callerCts = new CancellationTokenSource();
        var timeoutClient = new HttpClient(new DelayHandler(TimeSpan.FromSeconds(5), _mockFactory.Server.CreateHandler(), () => callerCts.Cancel()))
        {
            BaseAddress = new Uri("http://localhost"),
            Timeout = TimeSpan.FromMilliseconds(50)
        };

        using (var spTimeout = BuildAppServices(timeoutClient, approverCtx))
        {
            using var scopeTimeout = spTimeout.CreateScope();
            var decide = await DecideLatestAsync(scopeTimeout.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, ct: callerCts.Token);

            Assert.True(decide.IsSuccess);
            Assert.True(decide.Value.ReauthorizationRequired);
            Assert.Equal("AwaitingReauthorization", decide.Value.Approval.Status);
        }

        using (var spNormal = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx))
        {
            using var scopeNormal = spNormal.CreateScope();
            var reauth = await ReauthorizeLatestAsync(scopeNormal.ServiceProvider, approvalId);
            Assert.True(reauth.IsSuccess);
            Assert.Equal("Executed", reauth.Value.Approval.Status);
        }
    }

    [Fact]
    public async Task CrashBeforeDispatch_RecoversToAwaitingReauthorization_AndReauthCreatesSingleCr()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Crash before dispatch CR","summary":"No remote mutation before crash"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        // Simulate crash right after local claim (DispatchPending), BEFORE remote HTTP dispatch
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'DispatchPending',
                    approver_principal = 'user:approver-1',
                    decided_at = now(),
                    execution_intent_recorded_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx);
        foreach (var svc in sp2.GetServices<Microsoft.Extensions.Hosting.IHostedService>())
        {
            if (svc is WorkflowStartupRecoveryHostedService)
                await svc.StartAsync(CancellationToken.None);
        }

        using var scope2 = sp2.CreateScope();
        var reauth = await ReauthorizeLatestAsync(scope2.ServiceProvider, approvalId);
        Assert.True(reauth.IsSuccess);
        Assert.Equal("Executed", reauth.Value.Approval.Status);

        using var verifyClient = _mockFactory.CreateClient();
        verifyClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer",
            IssueToken("approver-1", "changerequests:read", TimeSpan.FromMinutes(5)));
        Assert.Equal(HttpStatusCode.OK, (await verifyClient.GetAsync("/change-requests/CR-503")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await verifyClient.GetAsync("/change-requests/CR-504")).StatusCode);
    }

    [Fact]
    public async Task ReauthorizeApproval_WhenTargetDrifted412_TransitionsToReconfirmationRequired()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "workorders:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        var approverToken = IssueToken("approver-1", "workorders:read workorders:write", TimeSpan.FromMinutes(10));
        approverCtx.Set("approver-1", [HemouRole.Approver], approverToken);

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "update_work_order",
                """{"id":"WO-1001","priority":"Critical"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        // Put into AwaitingReauthorization
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization',
                    approver_principal = 'user:approver-1',
                    decided_at = now(),
                    execution_intent_recorded_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        // Mutate WO-1001 externally in Mock API so ETag becomes "v2"
        using (var mockClient = _mockFactory.CreateClient())
        {
            mockClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", approverToken);
            using var patch = new HttpRequestMessage(HttpMethod.Patch, "/work-orders/WO-1001")
            {
                Content = new StringContent("""{"priority":"Low"}""", System.Text.Encoding.UTF8, "application/json")
            };
            patch.Headers.Add("Idempotency-Key", $"ext-mutate-{Guid.NewGuid():N}");
            patch.Headers.Add("If-Match", "\"v1\"");
            using var resp = await mockClient.SendAsync(patch);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx);
        using var scope2 = sp2.CreateScope();
        var sender = scope2.ServiceProvider.GetRequiredService<ISender>();
        var reauth = await ReauthorizeLatestAsync(scope2.ServiceProvider, approvalId);

        Assert.True(reauth.IsSuccess);
        Assert.True(reauth.Value.ReconfirmationRequired);
        Assert.Equal("ReconfirmationRequired", reauth.Value.Approval.Status);
        Assert.Equal("\"v2\"", reauth.Value.Approval.TargetVersionETag);

        var confirm = await DecideLatestAsync(scope2.ServiceProvider, approvalId, ApprovalDecisionAction.Confirm);
        Assert.True(confirm.IsSuccess);
        Assert.Equal("Executed", confirm.Value.Approval.Status);
    }

    [Fact]
    public async Task EditAndApprove_ChangingTargetIdOrAssetTag_ReturnsTargetChangeForbidden()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "workorders:read changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "workorders:read workorders:write changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid woApprovalId;
        Guid crApprovalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var sender = scope1.ServiceProvider.GetRequiredService<ISender>();
            woApprovalId = (await sender.Send(new StartWorkflowCommand(Guid.NewGuid(), "update_work_order", """{"id":"WO-1001","priority":"High"}""", []))).Value.Id;
            crApprovalId = (await sender.Send(new StartWorkflowCommand(Guid.NewGuid(), "create_change_request", """{"assetTag":"P-101","title":"T","summary":"S"}""", []))).Value.Id;
        }

        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx);
        using var scope2 = sp2.CreateScope();
        var approverSender = scope2.ServiceProvider.GetRequiredService<ISender>();

        var woRetarget = await DecideLatestAsync(scope2.ServiceProvider, woApprovalId, ApprovalDecisionAction.EditAndApprove, """{"id":"WO-1002","priority":"Critical"}""");
        Assert.True(woRetarget.IsFailure);
        Assert.Equal("workflow.target_change_forbidden", woRetarget.Error.Code);

        var crRetarget = await DecideLatestAsync(scope2.ServiceProvider, crApprovalId, ApprovalDecisionAction.EditAndApprove, """{"assetTag":"V-201","title":"T","summary":"S"}""");
        Assert.True(crRetarget.IsFailure);
        Assert.Equal("workflow.target_change_forbidden", crRetarget.Error.Code);
    }

    [Fact]
    public async Task Upstream401DuringDispatch_TransitionsToAwaitingReauthorization()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            approvalId = (await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"401 CR","summary":"Simulate upstream 401"}""",
                []))).Value.Id;
        }

        var unauthClient = new HttpClient(new AlwaysStatusHandler(HttpStatusCode.Unauthorized))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var sp401 = BuildAppServices(unauthClient, approverCtx);
        using var scope401 = sp401.CreateScope();
        var decide = await DecideLatestAsync(scope401.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);

        Assert.True(decide.IsSuccess);
        Assert.True(decide.Value.ReauthorizationRequired);
        Assert.Equal("AwaitingReauthorization", decide.Value.Approval.Status);
    }

    [Fact]
    public async Task StaleETag412_DuringDecision_TransitionsToReconfirmationRequired()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "workorders:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        var approverToken = IssueToken("approver-1", "workorders:read workorders:write", TimeSpan.FromMinutes(10));
        approverCtx.Set("approver-1", [HemouRole.Approver], approverToken);

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            approvalId = (await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "update_work_order",
                """{"id":"WO-1002","priority":"High"}""",
                []))).Value.Id;
        }

        using (var mockClient = _mockFactory.CreateClient())
        {
            mockClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", approverToken);
            using var patch = new HttpRequestMessage(HttpMethod.Patch, "/work-orders/WO-1002")
            {
                Content = new StringContent("""{"priority":"Low"}""", System.Text.Encoding.UTF8, "application/json")
            };
            patch.Headers.Add("Idempotency-Key", $"stale-setup-{Guid.NewGuid():N}");
            patch.Headers.Add("If-Match", "\"v1\"");
            using var resp = await mockClient.SendAsync(patch);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx);
        using var scope2 = sp2.CreateScope();
        var sender = scope2.ServiceProvider.GetRequiredService<ISender>();
        var driftResult = await DecideLatestAsync(scope2.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);

        Assert.True(driftResult.IsSuccess);
        Assert.True(driftResult.Value.ReconfirmationRequired);
        Assert.Equal("ReconfirmationRequired", driftResult.Value.Approval.Status);
        Assert.Equal("\"v2\"", driftResult.Value.Approval.TargetVersionETag);

        var confirmResult = await DecideLatestAsync(scope2.ServiceProvider, approvalId, ApprovalDecisionAction.Confirm);
        Assert.True(confirmResult.IsSuccess);
        Assert.Equal("Executed", confirmResult.Value.Approval.Status);
    }

    [Fact]
    public async Task Precondition412_WhenFreshDiffFails_PausesForReauthorizationInsteadOfFailed()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "workorders:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "workorders:read workorders:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            approvalId = (await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "update_work_order",
                """{"id":"WO-1001","priority":"High"}""",
                []))).Value.Id;
        }

        // First GET returns 200 (v1) so initial diff check passes; PATCH returns 412; second GET (fresh diff) returns 503
        var seqClient = new HttpClient(new SequenceStatusHandler(
            [
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"WO-1001","assetTag":"P-101","title":"T","priority":"Open","status":"Open","assignedTeam":"Team","dueDate":"2026-12-10"}""", System.Text.Encoding.UTF8, "application/json"),
                    Headers = { ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"") }
                },
                new HttpResponseMessage(HttpStatusCode.PreconditionFailed),
                new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            ]))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var spSeq = BuildAppServices(seqClient, approverCtx);
        using var scopeSeq = spSeq.CreateScope();
        var decide = await DecideLatestAsync(scopeSeq.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);

        Assert.True(decide.IsSuccess);
        Assert.True(decide.Value.ReauthorizationRequired);
        Assert.Equal("AwaitingReauthorization", decide.Value.Approval.Status);
    }

    [Fact]
    public async Task CrossApproverLostResponse_WithoutRequestedBy_ReplaysOriginalWithout422()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverACtx = new MutableUserContext();
        approverACtx.Set("approver-a", [HemouRole.Approver], IssueToken("approver-a", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        var approverBCtx = new MutableUserContext();
        approverBCtx.Set("approver-b", [HemouRole.Approver], IssueToken("approver-b", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Cross-approver CR","summary":"Omitted requestedBy"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        // Approver A's HTTP response is lost after Mock commits
        var dropClient = new HttpClient(new DropResponseHandler(_mockFactory.Server.CreateHandler()))
        {
            BaseAddress = new Uri("http://localhost")
        };
        using (var spDrop = BuildAppServices(dropClient, approverACtx))
        {
            using var scopeDrop = spDrop.CreateScope();
            var decide = await DecideLatestAsync(scopeDrop.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
            Assert.True(decide.IsSuccess);
            Assert.True(decide.Value.ReauthorizationRequired);
        }

        // Approver B retries with same key -> replays original resource without 422
        using (var spB = BuildAppServices(_mockFactory.CreateDefaultClient(), approverBCtx))
        {
            using var scopeB = spB.CreateScope();
            var reauth = await ReauthorizeLatestAsync(scopeB.ServiceProvider, approvalId);
            Assert.True(reauth.IsSuccess, reauth.IsFailure ? reauth.Error.Message : "");
            Assert.Equal("Executed", reauth.Value.Approval.Status);
            Assert.Equal("user:approver-b", reauth.Value.Approval.ExecutorPrincipal);
        }
    }

    [Fact]
    public async Task ExecutedApprovalWithStrandedWorkflowRun_StartupRecoveryFinalizesWithoutRedispatch()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        Guid workflowRunId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Stranded run CR","summary":"Executed approval with stranded run"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            workflowRunId = start.Value.WorkflowRunId;
        }

        // Simulate crash window where approval is Executed but workflow_run remained WaitingForApproval
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'Executed',
                    approver_principal = 'user:approver-1',
                    executor_principal = 'user:approver-1',
                    decided_at = now(),
                    executed_at = now(),
                    execution_intent_recorded_at = now(),
                    dispatch_attempted_at = now()
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx);
        foreach (var svc in sp2.GetServices<Microsoft.Extensions.Hosting.IHostedService>())
        {
            if (svc is WorkflowStartupRecoveryHostedService)
                await svc.StartAsync(CancellationToken.None);
        }

        using var scope2 = sp2.CreateScope();
        var run = await scope2.ServiceProvider.GetRequiredService<IWorkflowRunRepository>().GetByIdAsync(WorkflowRunId.From(workflowRunId));
        Assert.NotNull(run);
        Assert.Equal(WorkflowStatus.Completed, run.Status);
    }

    [Fact]
    public async Task ExchangedToken_With5sRemaining_Vs60sThreshold_PausesForReauthorizationWithoutDispatch()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            approvalId = (await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Short exchanged CR","summary":"5s exchanged token"}""",
                []))).Value.Id;
        }

        var shortExchangedToken = IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromSeconds(5));
        using var spShort = BuildAppServices(
            _mockFactory.CreateDefaultClient(),
            approverCtx,
            configureExtraServices: services =>
            {
                services.AddSingleton<IUserTokenExchangeStrategy>(new FixedTokenExchangeStrategy(shortExchangedToken));
            });

        using var scopeShort = spShort.CreateScope();
        var decide = await DecideLatestAsync(scopeShort.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
        Assert.True(decide.IsSuccess);
        Assert.True(decide.Value.ReauthorizationRequired);
        Assert.Equal("AwaitingReauthorization", decide.Value.Approval.Status);

        // Verify zero CR created in Mock (CR-503 does not exist)
        using var verifyClient = _mockFactory.CreateClient();
        verifyClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer",
            IssueToken("approver-1", "changerequests:read", TimeSpan.FromMinutes(5)));
        Assert.Equal(HttpStatusCode.NotFound, (await verifyClient.GetAsync("/change-requests/CR-503")).StatusCode);
    }

    [Fact]
    public async Task ApprovalDecision_PublishesRedactedAuditAndDomainNotifications_WithZeroTokens()
    {
        var auditSpy = new SpyAuditHandler();
        var domainSpy = new SpyDomainEventHandler();

        var engineerCtx = new MutableUserContext();
        var engToken = IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10));
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], engToken);

        var approverCtx = new MutableUserContext();
        var appToken = IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10));
        approverCtx.Set("approver-1", [HemouRole.Approver], appToken);

        Guid approvalId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx, s =>
        {
            s.AddSingleton<INotificationHandler<ApprovalDecisionAudited>>(auditSpy);
            s.AddSingleton<INotificationHandler<Hemou.Application.Common.DomainEventNotification>>(domainSpy);
        }))
        {
            using var scope1 = sp1.CreateScope();
            approvalId = (await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Audit spy CR","summary":"Verify audit emissions"}""",
                []))).Value.Id;
        }

        using (var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx, s =>
        {
            s.AddSingleton<INotificationHandler<ApprovalDecisionAudited>>(auditSpy);
            s.AddSingleton<INotificationHandler<Hemou.Application.Common.DomainEventNotification>>(domainSpy);
        }))
        {
            using var scope2 = sp2.CreateScope();
            var decide = await DecideLatestAsync(scope2.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
            Assert.True(decide.IsSuccess);
        }

        Assert.Contains(auditSpy.Events, e => e.ApprovalId == approvalId && e.Outcome == "Executed" && e.ApproverPrincipal == "user:approver-1" && e.ExecutorPrincipal == "user:approver-1");
        Assert.Contains(domainSpy.Events, e => e is ApprovalGranted);
        Assert.Contains(domainSpy.Events, e => e is WriteToolExecuted);

        var serializedAudit = JsonSerializer.Serialize(auditSpy.Events);
        Assert.DoesNotContain(engToken, serializedAudit, StringComparison.Ordinal);
        Assert.DoesNotContain(appToken, serializedAudit, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", serializedAudit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentFrameworkCheckpoint_PersistsAndRestoresAcrossFreshHost_AndRejectsCorruptedCheckpoint()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        Guid workflowRunId;
        string persistedCheckpointId;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"AF resume proof","summary":"Verify AF checkpoint restore"}""",
                []));
            Assert.True(start.IsSuccess);
            workflowRunId = start.Value.WorkflowRunId;

            var run1 = await scope1.ServiceProvider.GetRequiredService<IWorkflowRunRepository>()
                .GetByIdAsync(WorkflowRunId.From(workflowRunId));
            Assert.NotNull(run1);
            using var cpDoc = JsonDocument.Parse(run1.SerializedAgentState.Json);
            persistedCheckpointId = cpDoc.RootElement.GetProperty("checkpointId").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(persistedCheckpointId));
        }

        // Fresh DI host over same Postgres DB
        using var sp2 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx);
        using var scope2 = sp2.CreateScope();
        var runRepo2 = scope2.ServiceProvider.GetRequiredService<IWorkflowRunRepository>();
        var runner2 = scope2.ServiceProvider.GetRequiredService<IWorkflowRunner>();

        var loadedRun = await runRepo2.GetByIdAsync(WorkflowRunId.From(workflowRunId));
        Assert.NotNull(loadedRun);

        const string deliveredResult = """{"id":"CR-999","status":"PendingApproval"}""";
        var finalState = await runner2.ResumeAndCompleteAsync(loadedRun, deliveredResult);
        using var finalDoc = JsonDocument.Parse(finalState.Json);
        Assert.Equal(persistedCheckpointId, finalDoc.RootElement.GetProperty("resumedCheckpointId").GetString());
        Assert.Equal($"completed:{deliveredResult}", finalDoc.RootElement.GetProperty("completionOutput").GetString());

        // Negative test: corrupted/missing checkpoint state must fail explicitly (no silent fresh run)
        var corruptedRun = WorkflowRun.Start(Guid.NewGuid(), new Principal(PrincipalKind.User, "engineer-1"), null, DateTimeOffset.UtcNow);
        corruptedRun.PauseForApproval(
            ApprovalId.New(),
            "create_change_request",
            "P-101",
            new SerializedAgentState("""{"checkpointId":"missing","pendingRequestId":"missing","checkpointsJson":"{}","indexJson":"{}"}"""),
            DateTimeOffset.UtcNow);

        await Assert.ThrowsAnyAsync<Exception>(() => runner2.ResumeAndCompleteAsync(corruptedRun, deliveredResult));
    }

    [Fact]
    public async Task DecideApproval_ClockAdvancesPastExpiryDuringAsyncPrep_ExpiresCleanlyWithoutDispatch()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        var appToken = IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10));
        approverCtx.Set("approver-1", [HemouRole.Approver], appToken);

        Guid approvalId;
        DateTimeOffset expiresAt;
        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var start = await scope1.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Delayed decide expiry","summary":"Expires during async prep"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            expiresAt = start.Value.ExpiresAtUtc;
        }

        var clock = new AdvanceableTimeProvider(expiresAt.AddMinutes(-5));
        using var sp2 = BuildAppServices(
            _mockFactory.CreateDefaultClient(),
            approverCtx,
            services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton<IUserTokenExchangeStrategy>(new ClockAdvancingTokenExchangeStrategy(
                    appToken,
                    () => clock.SetUtcNow(expiresAt.AddSeconds(1))));
            });

        using var scope2 = sp2.CreateScope();
        var decide = await DecideLatestAsync(scope2.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
        Assert.True(decide.IsFailure);
        Assert.Equal("workflow.approval_expired", decide.Error.Code);

        var reloaded = await scope2.ServiceProvider.GetRequiredService<IApprovalRequestRepository>()
            .GetByIdAsync(ApprovalId.From(approvalId));
        Assert.NotNull(reloaded);
        Assert.Equal(ApprovalStatus.Expired, reloaded.Status);
        Assert.Null(reloaded.DispatchAttemptedAtUtc);
    }

    [Fact]
    public async Task ReauthorizeApproval_ClockAdvancesPastExpiryDuringTokenExchange_ExpiresNeverDispatched_ReconcilesAlreadyDispatched()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        var appToken = IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10));
        approverCtx.Set("approver-1", [HemouRole.Approver], appToken);

        Guid neverDispatchedId;
        Guid alreadyDispatchedId;
        string alreadyDispatchedKey;
        DateTimeOffset expiresAt;

        using (var sp1 = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope1 = sp1.CreateScope();
            var sender = scope1.ServiceProvider.GetRequiredService<ISender>();
            var start1 = await sender.Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Never dispatched reauth","summary":"Should expire"}""",
                []));
            neverDispatchedId = start1.Value.Id;
            expiresAt = start1.Value.ExpiresAtUtc;

            var start2 = await sender.Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Already dispatched reauth","summary":"Should reconcile"}""",
                []));
            alreadyDispatchedId = start2.Value.Id;
            alreadyDispatchedKey = start2.Value.IdempotencyKey;
        }

        // Put #1 into AwaitingReauthorization with dispatch_attempted_at = NULL
        // Put #2 into AwaitingReauthorization with dispatch_attempted_at != NULL and commit CR in Mock
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization', approver_principal = 'user:approver-1', decided_at = now(), execution_intent_recorded_at = now()
                WHERE id = @Id1;

                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization', approver_principal = 'user:approver-1', decided_at = now(), execution_intent_recorded_at = now(), dispatch_attempted_at = now()
                WHERE id = @Id2;
                """,
                new { Id1 = neverDispatchedId, Id2 = alreadyDispatchedId });
        }

        using (var mockClient = _mockFactory.CreateClient())
        {
            mockClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", appToken);
            using var req = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
            {
                Content = new StringContent("""{"assetTag":"P-101","title":"Already dispatched reauth","summary":"Should reconcile","requestedBy":"engineer-1"}""", System.Text.Encoding.UTF8, "application/json")
            };
            req.Headers.Add("Idempotency-Key", alreadyDispatchedKey);
            using var resp = await mockClient.SendAsync(req);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        var clock1 = new AdvanceableTimeProvider(expiresAt.AddMinutes(-5));
        using (var spNever = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx, services =>
        {
            services.AddSingleton<TimeProvider>(clock1);
            services.AddSingleton<IUserTokenExchangeStrategy>(new ClockAdvancingTokenExchangeStrategy(
                appToken,
                () => clock1.SetUtcNow(expiresAt.AddSeconds(1))));
        }))
        {
            using var scopeNever = spNever.CreateScope();
            var reauthNever = await ReauthorizeLatestAsync(scopeNever.ServiceProvider, neverDispatchedId);
            Assert.True(reauthNever.IsFailure);
            Assert.Equal("workflow.approval_expired", reauthNever.Error.Code);

            var reloaded = await scopeNever.ServiceProvider.GetRequiredService<IApprovalRequestRepository>()
                .GetByIdAsync(ApprovalId.From(neverDispatchedId));
            Assert.NotNull(reloaded);
            Assert.Equal(ApprovalStatus.Expired, reloaded.Status);
        }

        var clock2 = new AdvanceableTimeProvider(expiresAt.AddMinutes(-5));
        using (var spDispatched = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx, services =>
        {
            services.AddSingleton<TimeProvider>(clock2);
            services.AddSingleton<IUserTokenExchangeStrategy>(new ClockAdvancingTokenExchangeStrategy(
                appToken,
                () => clock2.SetUtcNow(expiresAt.AddSeconds(1))));
        }))
        {
            using var scopeDispatched = spDispatched.CreateScope();
            var reauthDispatched = await ReauthorizeLatestAsync(scopeDispatched.ServiceProvider, alreadyDispatchedId);
            Assert.True(reauthDispatched.IsSuccess, reauthDispatched.IsFailure ? reauthDispatched.Error.Message : "");
            Assert.Equal("Executed", reauthDispatched.Value.Approval.Status);
        }
    }

    [Fact]
    public async Task EditAndApprove_ShortLivedToken_AndSeparationOfDuties()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer, HemouRole.Approver], IssueToken("engineer-1", "workorders:read workorders:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope = sp.CreateScope();
            var start = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "update_work_order",
                """{"id":"WO-1001","priority":"High"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        // 1. SoD violation: requester holds Approver role but cannot approve own request
        using (var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var scope = sp.CreateScope();
            var sodResult = await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
            Assert.True(sodResult.IsFailure);
            Assert.Equal("workflow.separation_of_duties_violation", sodResult.Error.Code);
        }

        // 2. Short-lived token (< 60s) -> reauthorization_required
        var shortLivedCtx = new MutableUserContext();
        shortLivedCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "workorders:read workorders:write", TimeSpan.FromSeconds(20)));
        using (var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), shortLivedCtx))
        {
            using var scope = sp.CreateScope();
            var shortResult = await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve);
            Assert.True(shortResult.IsFailure);
            Assert.Equal("workflow.reauthorization_required", shortResult.Error.Code);
        }

        // 3. EditAndApprove -> ReconfirmationRequired -> Confirm
        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "workorders:read workorders:write", TimeSpan.FromMinutes(10)));
        using (var sp = BuildAppServices(_mockFactory.CreateDefaultClient(), approverCtx))
        {
            using var scope = sp.CreateScope();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();

            var editResult = await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.EditAndApprove, """{"id":"WO-1001","priority":"Critical"}""", "Escalate to Critical");

            Assert.True(editResult.IsSuccess);
            Assert.True(editResult.Value.ReconfirmationRequired);
            Assert.Equal("ReconfirmationRequired", editResult.Value.Approval.Status);

            var confirmResult = await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Confirm, decisionNote: "Confirmed Critical");

            Assert.True(confirmResult.IsSuccess);
            Assert.Equal("Executed", confirmResult.Value.Approval.Status);
            Assert.Contains("Critical", confirmResult.Value.ExecutionResponseJson);
        }
    }

    [Fact]
    public async Task PostgresDispatchLease_WorkerSweepSkipsLiveApiDispatchPastStaleCutoff_AndRecoversAfterLeaseEnds()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid liveApprovalId;
        Guid abandonedApprovalId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var sender = seedScope.ServiceProvider.GetRequiredService<ISender>();

            var liveStart = await sender.Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Live slow dispatch CR","summary":"Verify Postgres dispatch lease protects live API dispatch"}""",
                []));
            Assert.True(liveStart.IsSuccess);
            liveApprovalId = liveStart.Value.Id;

            var abandonedStart = await sender.Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Abandoned dispatch CR","summary":"Verify worker sweep recovers once Postgres lease drops"}""",
                []));
            Assert.True(abandonedStart.IsSuccess);
            abandonedApprovalId = abandonedStart.Value.Id;
        }

        // Put abandonedApprovalId in DispatchPending backdated past the stale cutoff and hold a real Postgres lease for it
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'DispatchPending',
                    approver_principal = 'user:approver-1',
                    decided_at = now() - interval '10 minutes',
                    execution_intent_recorded_at = now() - interval '10 minutes',
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = abandonedApprovalId });
        }

        var dispatchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDispatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), dispatchStarted, releaseDispatch))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var spApi = BuildAppServices(blockingClient, approverCtx);
        using var spWorker = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx);

        var apiDispatchTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, liveApprovalId, ApprovalDecisionAction.Approve, decisionNote: "Slow live dispatch");
        });

        await dispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Backdate liveApprovalId past the stale cutoff while the real API HTTP dispatch is still in flight
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET execution_intent_recorded_at = now() - interval '10 minutes',
                    decided_at = now() - interval '10 minutes'
                WHERE id = @Id;
                """,
                new { Id = liveApprovalId });
        }

        var apiLeaseProvider = spApi.GetRequiredService<IApprovalDispatchLeaseProvider>();
        var abandonedLeaseResult = await apiLeaseProvider.TryAcquireAsync(ApprovalId.From(abandonedApprovalId));
        Assert.True(abandonedLeaseResult.IsAcquired);
        var abandonedLease = abandonedLeaseResult.Lease!;

        // Worker sweep runs while both real Postgres leases are held: both approvals must remain DispatchPending
        var workerSweep = spWorker.GetRequiredService<ApprovalExpirySweepService>();
        await workerSweep.SweepOnceAsync(CancellationToken.None);

        using (var checkScope = spWorker.CreateScope())
        {
            var repo = checkScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            Assert.Equal(ApprovalStatus.DispatchPending, (await repo.GetByIdAsync(ApprovalId.From(liveApprovalId)))!.Status);
            Assert.Equal(ApprovalStatus.DispatchPending, (await repo.GetByIdAsync(ApprovalId.From(abandonedApprovalId)))!.Status);
        }

        // Release live API dispatch -> must succeed and commit Executed without row-version conflict
        releaseDispatch.SetResult();
        var liveResult = await apiDispatchTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(liveResult.IsSuccess, liveResult.IsFailure ? liveResult.Error.Message : "");
        Assert.Equal("Executed", liveResult.Value.Approval.Status);

        // End the abandoned dispatch session while its approval is still DispatchPending -> next sweep must recover it
        await abandonedLease.DisposeAsync();
        await workerSweep.SweepOnceAsync(CancellationToken.None);

        using (var checkScope2 = spWorker.CreateScope())
        {
            var repo = checkScope2.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            Assert.Equal(ApprovalStatus.AwaitingReauthorization, (await repo.GetByIdAsync(ApprovalId.From(abandonedApprovalId)))!.Status);
        }
    }

    [Fact]
    public async Task StrandedRecovery_WithCorruptCheckpointRow_SkipsCorruptRunAndFinalizesHealthyRun_AndPartialIndexExists()
    {
        // Verify non-transactional migration 0024 concurrent indexes exist on workflow tables
        await using (var idxConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await idxConn.OpenAsync();
            var indexDef = await idxConn.QuerySingleOrDefaultAsync<string>(
                """
                SELECT indexdef
                FROM pg_indexes
                WHERE schemaname = 'workflow'
                  AND tablename = 'workflow_runs'
                  AND indexname = 'ix_workflow_runs_active_updated_at';
                """);
            Assert.NotNull(indexDef);
            Assert.Contains("updated_at", indexDef, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Running", indexDef, StringComparison.Ordinal);
            Assert.Contains("WaitingForApproval", indexDef, StringComparison.Ordinal);

            var statusIdxDef = await idxConn.QuerySingleOrDefaultAsync<string>(
                """
                SELECT indexdef
                FROM pg_indexes
                WHERE schemaname = 'workflow'
                  AND tablename = 'approval_requests'
                  AND indexname = 'ix_approval_requests_status_updated_at';
                """);
            Assert.NotNull(statusIdxDef);
            Assert.Contains("status_updated_at", statusIdxDef, StringComparison.OrdinalIgnoreCase);
        }

        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        Guid corruptRunId = Guid.NewGuid();
        Guid healthyRunId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var sender = seedScope.ServiceProvider.GetRequiredService<ISender>();
            var start = await sender.Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Healthy stranded CR","summary":"Should finalize despite corrupt peer"}""",
                []));
            Assert.True(start.IsSuccess);
            healthyRunId = start.Value.WorkflowRunId;

            await using var conn = new NpgsqlConnection(postgres.ConnectionString);
            await conn.OpenAsync();

            // Mark healthy run's approval Executed while run remains WaitingForApproval
            await conn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'Executed',
                    approver_principal = 'user:approver-1',
                    executor_principal = 'user:approver-1',
                    decided_at = now(),
                    executed_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = start.Value.Id });

            // Insert an older corrupt workflow_run containing a forbidden 'token' property in serialized_agent_state + Executed approval
            var corruptApprovalId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO workflow.workflow_runs
                    (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state, created_at, updated_at, row_version)
                VALUES
                    (@RunId, @ConvId, 'user:engineer-1', '{}'::uuid[], 'WaitingForApproval', '{"token":"forbidden-secret"}'::jsonb, now() - interval '30 minutes', now() - interval '30 minutes', 1);

                INSERT INTO workflow.approval_requests
                    (id, workflow_run_id, tool_name, target_resource, before_state, after_state, final_validated_args, involved_document_ids, requester_principal, approver_principal, executor_principal, status, idempotency_key, payload_hash, expires_at, decided_at, executed_at, created_at, row_version)
                VALUES
                    (@ApprovalId, @RunId, 'create_change_request', 'P-101', '{}'::jsonb, '{}'::jsonb, '{}'::jsonb, '{}'::uuid[], 'user:engineer-1', 'user:approver-1', 'user:approver-1', 'Executed', @IdemKey, @PayloadHash, now() + interval '1 hour', now(), now(), now() - interval '30 minutes', 2);
                """,
                new
                {
                    RunId = corruptRunId,
                    ConvId = Guid.NewGuid(),
                    ApprovalId = corruptApprovalId,
                    IdemKey = Guid.NewGuid().ToString("N"),
                    PayloadHash = new string('c', 64)
                });
        }

        using var spWorker = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx);
        foreach (var svc in spWorker.GetServices<Microsoft.Extensions.Hosting.IHostedService>())
        {
            if (svc is WorkflowStartupRecoveryHostedService)
                await svc.StartAsync(CancellationToken.None);
        }

        await using (var verifyConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await verifyConn.OpenAsync();
            var healthyStatus = await verifyConn.QuerySingleAsync<string>(
                "SELECT status FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = healthyRunId });
            var corruptStatus = await verifyConn.QuerySingleAsync<string>(
                "SELECT status FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = corruptRunId });

            Assert.Equal("Completed", healthyStatus);
            Assert.Equal("WaitingForApproval", corruptStatus);

            // Clean up corrupt row so other tests in the shared fixture aren't affected
            await verifyConn.ExecuteAsync("DELETE FROM workflow.workflow_runs WHERE id = @Id;", new { Id = corruptRunId });
        }
    }

    [Fact]
    public async Task PostgresDispatchLease_PgTerminateBackend_TriggersLeaseLostToken_AndCancelsInFlightDispatch()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Lease drop CR","summary":"Terminating backend cancels in-flight dispatch"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        var dispatchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), dispatchStarted, neverRelease))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var spApi = BuildAppServices(
            blockingClient,
            approverCtx,
            extraConfig: new Dictionary<string, string?>
            {
                ["Hemou:Workflows:DispatchLeaseHeartbeatIntervalSeconds"] = "1"
            });

        var decideTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Kill lease test");
        });

        await dispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Terminate the PostgreSQL backend holding the advisory lock for this approval
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            var terminated = await adminConn.ExecuteScalarAsync<int>(
                """
                SELECT count(*)::int
                FROM (
                    SELECT pg_terminate_backend(pid)
                    FROM pg_locks
                    WHERE locktype = 'advisory'
                      AND granted = true
                      AND pid <> pg_backend_pid()
                ) t;
                """);
            Assert.True(terminated >= 1, "Expected at least one advisory-lock backend session to be terminated.");
        }

        // Dispatch MUST be cancelled promptly via LeaseLostToken (neverRelease is never completed)
        var outcome = await decideTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(outcome.IsSuccess, outcome.IsFailure ? outcome.Error.Message : "");
        Assert.True(outcome.Value.ReauthorizationRequired);
        Assert.Equal("AwaitingReauthorization", outcome.Value.Approval.Status);
    }

    [Fact]
    public async Task PostgresDispatchLeaseProvider_DistinguishesCapacityExhausted_FromAlreadyDispatched()
    {
        var dbOpts = Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString });
        var cappedProvider = new PostgresApprovalDispatchLeaseProvider(
            dbOpts,
            NullLogger<PostgresApprovalDispatchLeaseProvider>.Instance,
            Options.Create(new WorkflowsOptions
            {
                MaxConcurrentDispatchLeases = 1,
                DispatchLeaseAcquireTimeoutSeconds = 0,
                DispatchLeaseHeartbeatIntervalSeconds = 5
            }));

        var secondHostProvider = new PostgresApprovalDispatchLeaseProvider(
            dbOpts,
            NullLogger<PostgresApprovalDispatchLeaseProvider>.Instance,
            Options.Create(new WorkflowsOptions
            {
                MaxConcurrentDispatchLeases = 2,
                DispatchLeaseAcquireTimeoutSeconds = 0,
                DispatchLeaseHeartbeatIntervalSeconds = 5
            }));

        var approvalA = ApprovalId.New();
        var approvalB = ApprovalId.New();

        var acquiredA = await cappedProvider.TryAcquireAsync(approvalA);
        Assert.Equal(ApprovalDispatchLeaseStatus.Acquired, acquiredA.Status);
        Assert.NotNull(acquiredA.Lease);

        await using (acquiredA.Lease!)
        {
            // Different approval on the same cap=1 host -> CapacityExhausted (NOT AlreadyDispatched)
            var exhaustedB = await cappedProvider.TryAcquireAsync(approvalB);
            Assert.Equal(ApprovalDispatchLeaseStatus.CapacityExhausted, exhaustedB.Status);
            Assert.Null(exhaustedB.Lease);

            // Same approval on a separate host with free capacity -> AlreadyDispatched (real PG advisory lock contention)
            var contendedA = await secondHostProvider.TryAcquireAsync(approvalA);
            Assert.Equal(ApprovalDispatchLeaseStatus.AlreadyDispatched, contendedA.Status);
            Assert.Null(contendedA.Lease);
        }

        // Once lease A is released, approvalB acquires cleanly
        var acquiredB = await cappedProvider.TryAcquireAsync(approvalB);
        Assert.Equal(ApprovalDispatchLeaseStatus.Acquired, acquiredB.Status);
        Assert.NotNull(acquiredB.Lease);
        await acquiredB.Lease!.DisposeAsync();
    }

    [Fact]
    public async Task ClientDisconnectAfterDurableClaim_DoesNotCancelInFlightDispatch_AndCommitsExecuted()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Client disconnect CR","summary":"ADR-0009 post-claim disconnect must not cancel write"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        var postStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), postStarted, releasePost))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var callerCts = new CancellationTokenSource();
        using var spApi = BuildAppServices(blockingClient, approverCtx);

        var decideTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, ct: callerCts.Token);
        });

        await postStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Client disconnects mid-dispatch; upstream POST must NOT be cancelled
        await callerCts.CancelAsync();
        await Task.Delay(150);
        Assert.False(decideTask.IsCompleted);

        releasePost.SetResult();
        var outcome = await decideTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(outcome.IsSuccess, outcome.IsFailure ? outcome.Error.Message : "");
        Assert.Equal("Executed", outcome.Value.Approval.Status);
    }

    [Fact]
    public async Task SuccessfulWrite_WhenRecoveryPausedApprovalConcurrently_ReconcilesExecutedInFreshScope()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        Guid runId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Reconcile race CR","summary":"Reconcile successful external write after concurrent pause"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            runId = start.Value.WorkflowRunId;
        }

        var postStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), postStarted, releasePost))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var spApi = BuildAppServices(blockingClient, approverCtx);
        var decideTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Race reconcile");
        });

        await postStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Simulate recovery pausing the row to AwaitingReauthorization after lease loss while upstream write succeeds
        await using (var raceConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await raceConn.OpenAsync();
            await raceConn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization',
                    decision_note = 'Simulated concurrent recovery pause',
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        // Upstream write succeeds -> handler must reconcile in a fresh scope and commit Executed + Completed
        releasePost.SetResult();
        var outcome = await decideTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(outcome.IsSuccess, outcome.IsFailure ? outcome.Error.Message : "");
        Assert.Equal("Executed", outcome.Value.Approval.Status);

        await using var verifyConn = new NpgsqlConnection(postgres.ConnectionString);
        await verifyConn.OpenAsync();
        var approvalStatus = await verifyConn.QuerySingleAsync<string>(
            "SELECT status FROM workflow.approval_requests WHERE id = @Id;",
            new { Id = approvalId });
        var runStatus = await verifyConn.QuerySingleAsync<string>(
            "SELECT status FROM workflow.workflow_runs WHERE id = @Id;",
            new { Id = runId });
        Assert.Equal("Executed", approvalStatus);
        Assert.Equal("Completed", runStatus);
    }

    [Fact]
    public async Task SuccessfulWrite_WithMaxPoolSize1_ReleasesConnectionBeforeFreshScopeReconciliation()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        Guid runId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Pool=1 reconcile CR","summary":"Verify rollback closes pooled connection before fresh-scope reload"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            runId = start.Value.WorkflowRunId;
        }

        var postStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), postStarted, releasePost))
        {
            BaseAddress = new Uri("http://localhost")
        };

        var pool1ConnStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            MaxPoolSize = 1,
            Timeout = 5
        }.ConnectionString;

        using var spApi = BuildAppServices(
            blockingClient,
            approverCtx,
            extraConfig: new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = pool1ConnStr
            });

        var decideTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Pool=1 test");
        });

        await postStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        await using (var raceConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await raceConn.OpenAsync();
            await raceConn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization',
                    decision_note = 'Concurrent pause under pool=1',
                    status_updated_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        releasePost.SetResult();
        var outcome = await decideTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(outcome.IsSuccess, outcome.IsFailure ? outcome.Error.Message : "");
        Assert.Equal("Executed", outcome.Value.Approval.Status);

        await using var verifyConn = new NpgsqlConnection(postgres.ConnectionString);
        await verifyConn.OpenAsync();
        Assert.Equal("Completed", await verifyConn.QuerySingleAsync<string>(
            "SELECT status FROM workflow.workflow_runs WHERE id = @Id;",
            new { Id = runId }));
    }

    [Fact]
    public async Task SuccessfulWrite_WhenNewerAttemptReclaimedApproval_RefusesToOverwriteNewerDispatch()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Fenced reconcile CR","summary":"Do not overwrite newer dispatch attempt"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
        }

        var postStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), postStarted, releasePost))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var spApi = BuildAppServices(blockingClient, approverCtx);
        var decideTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Attempt 1");
        });

        await postStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Simulate a newer claim by approver-2 with a newer execution_intent_recorded_at
        await using (var raceConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await raceConn.OpenAsync();
            await raceConn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'DispatchPending',
                    approver_principal = 'user:approver-2',
                    execution_intent_recorded_at = now() + interval '10 seconds',
                    status_updated_at = now(),
                    row_version = row_version + 2
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        releasePost.SetResult();
        var outcome = await decideTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(outcome.IsFailure);
        Assert.Equal("workflow.concurrent_claim_conflict", outcome.Error.Code);

        // Newer attempt's row must remain untouched
        await using var verifyConn = new NpgsqlConnection(postgres.ConnectionString);
        await verifyConn.OpenAsync();
        var row = await verifyConn.QuerySingleAsync<(string Status, string Approver)>(
            "SELECT status, approver_principal FROM workflow.approval_requests WHERE id = @Id;",
            new { Id = approvalId });
        Assert.Equal("DispatchPending", row.Status);
        Assert.Equal("user:approver-2", row.Approver);
    }

    [Fact]
    public async Task SuccessfulWrite_AfterLeaseLoss_WithMaxConcurrentDispatchLeases1_DisposesLostLeaseAndReconciles()
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        Guid runId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Cap=1 lost lease CR","summary":"Dispose lost lease before acquiring replacement"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            runId = start.Value.WorkflowRunId;
        }

        var postStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), postStarted, releasePost))
        {
            BaseAddress = new Uri("http://localhost")
        };

        var singleSlotProvider = new SingleSlotLosingFirstLeaseProvider();
        using var spApi = BuildAppServices(
            blockingClient,
            approverCtx,
            configureExtraServices: services =>
            {
                services.AddSingleton<IApprovalDispatchLeaseProvider>(singleSlotProvider);
            });

        var decideTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Cap=1 lease replace");
        });

        await postStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Simulate lease becoming unusable right after upstream write starts AND recovery pausing the row concurrently
        singleSlotProvider.MarkFirstLeaseUnusable();
        await using (var raceConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await raceConn.OpenAsync();
            await raceConn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization',
                    decision_note = 'Paused while lease dropped',
                    status_updated_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        releasePost.SetResult();
        var outcome = await decideTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(outcome.IsSuccess, outcome.IsFailure ? outcome.Error.Message : "");
        Assert.Equal("Executed", outcome.Value.Approval.Status);
        Assert.Equal(2, singleSlotProvider.AcquireCount);

        await using var verifyConn = new NpgsqlConnection(postgres.ConnectionString);
        await verifyConn.OpenAsync();
        Assert.Equal("Completed", await verifyConn.QuerySingleAsync<string>(
            "SELECT status FROM workflow.workflow_runs WHERE id = @Id;",
            new { Id = runId }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuccessfulWrite_WhenWorkflowRunAlreadyCompletedConcurrently_SkipsResumeAndReconcilesCleanly(
        bool viaReauthorize)
    {
        var engineerCtx = new MutableUserContext();
        engineerCtx.Set("engineer-1", [HemouRole.Engineer], IssueToken("engineer-1", "changerequests:read", TimeSpan.FromMinutes(10)));

        var approverCtx = new MutableUserContext();
        approverCtx.Set("approver-1", [HemouRole.Approver], IssueToken("approver-1", "changerequests:read changerequests:write", TimeSpan.FromMinutes(10)));

        Guid approvalId;
        Guid runId;
        using (var spSeed = BuildAppServices(_mockFactory.CreateDefaultClient(), engineerCtx))
        {
            using var seedScope = spSeed.CreateScope();
            var start = await seedScope.ServiceProvider.GetRequiredService<ISender>().Send(new StartWorkflowCommand(
                Guid.NewGuid(),
                "create_change_request",
                """{"assetTag":"P-101","title":"Terminal run race CR","summary":"Already completed run must skip ResumeAndCompleteAsync"}""",
                []));
            Assert.True(start.IsSuccess);
            approvalId = start.Value.Id;
            runId = start.Value.WorkflowRunId;
        }

        if (viaReauthorize)
        {
            await using var prepConn = new NpgsqlConnection(postgres.ConnectionString);
            await prepConn.OpenAsync();
            await prepConn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'AwaitingReauthorization',
                    approver_principal = 'user:approver-1',
                    decided_at = now(),
                    execution_intent_recorded_at = now(),
                    status_updated_at = now(),
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { Id = approvalId });
        }

        var postStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingClient = new HttpClient(new BlockingPostHandler(_mockFactory.Server.CreateHandler(), postStarted, releasePost))
        {
            BaseAddress = new Uri("http://localhost")
        };

        using var spApi = BuildAppServices(blockingClient, approverCtx);
        var handlerTask = Task.Run(async () =>
        {
            using var scope = spApi.CreateScope();
            return viaReauthorize
                ? await ReauthorizeLatestAsync(scope.ServiceProvider, approvalId)
                : await DecideLatestAsync(scope.ServiceProvider, approvalId, ApprovalDecisionAction.Approve, decisionNote: "Terminal run test");
        });

        await postStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Simulate a newer attempt completing BOTH the approval and the workflow run (replacing checkpointId JSON with completed JSON!)
        await using (var raceConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await raceConn.OpenAsync();
            await raceConn.ExecuteAsync(
                """
                UPDATE workflow.approval_requests
                SET status = 'Executed',
                    executor_principal = 'user:approver-2',
                    executed_at = now(),
                    status_updated_at = now(),
                    row_version = row_version + 2
                WHERE id = @ApprovalId;

                UPDATE workflow.workflow_runs
                SET status = 'Completed',
                    serialized_agent_state = '{"completed":true}'::jsonb,
                    updated_at = now(),
                    row_version = row_version + 1
                WHERE id = @RunId;
                """,
                new { ApprovalId = approvalId, RunId = runId });
        }

        // Release upstream write -> handler must detect terminal WorkflowRun, skip ResumeAndCompleteAsync, and reconcile cleanly!
        releasePost.SetResult();
        var outcome = await handlerTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(outcome.IsSuccess, outcome.IsFailure ? outcome.Error.Message : "");
        Assert.Equal("Executed", outcome.Value.Approval.Status);
    }

    private ServiceProvider BuildAppServices(
        HttpClient mockHttpClient,
        MutableUserContext userContext,
        Action<IServiceCollection>? configureExtraServices = null,
        IDictionary<string, string?>? extraConfig = null)
    {
        var configValues = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "false",
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:Tools:InternalApiBaseUrl"] = "http://localhost",
                ["Hemou:Tools:EnabledTools:0"] = "create_change_request",
                ["Hemou:Tools:EnabledTools:1"] = "update_work_order",
                ["Hemou:Workflows:EnforceSeparationOfDuties"] = "true",
                ["Hemou:Workflows:MinRemainingTokenLifetimeSeconds"] = "60"
            };

        if (extraConfig is not null)
        {
            foreach (var kv in extraConfig)
                configValues[kv.Key] = kv.Value;
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        services.AddHemouWorkflow(config);

        services.AddSingleton<ICurrentUserAccessor>(userContext);
        services.AddSingleton<IUserTokenAccessor>(userContext);
        services.AddSingleton<IDocumentAclChecker>(new AllowAllDocumentAclChecker());
        services.AddSingleton(new MockInternalApiClient(mockHttpClient));
        configureExtraServices?.Invoke(services);

        return services.BuildServiceProvider();
    }

    private static WebApplicationFactory<MockInternalApiMarker> CreateMockFactory(string dbPath)
    {
        return new WebApplicationFactory<MockInternalApiMarker>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MockInternalApi:Auth:Authority"] = Issuer,
                        ["MockInternalApi:Auth:ValidIssuers:0"] = Issuer,
                        ["MockInternalApi:Auth:ValidAudiences:0"] = "hemou-api",
                        ["MockInternalApi:Auth:RequireHttpsMetadata"] = "false",
                        ["MockInternalApi:Storage:DatabasePath"] = dbPath
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        options.Configuration = new OpenIdConnectConfiguration
                        {
                            Issuer = Issuer,
                            SigningKeys = { TestKey }
                        };
                        options.TokenValidationParameters.IssuerSigningKey = TestKey;
                    });
                });
            });
    }

    private static string IssueToken(string subject, string scope, TimeSpan lifetime)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var credentials = new SigningCredentials(TestKey, SecurityAlgorithms.RsaSha256);
        var now = DateTime.UtcNow;

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: "hemou-api",
            claims:
            [
                new Claim("sub", subject),
                new Claim("scope", scope)
            ],
            notBefore: now.AddMinutes(-1),
            expires: now.Add(lifetime),
            signingCredentials: credentials);

        return handler.WriteToken(token);
    }

    private static async Task<Result<DecideApprovalOutcomeDto>> DecideLatestAsync(
        IServiceProvider scopeServices,
        Guid approvalId,
        ApprovalDecisionAction action,
        string? editedArgsJson = null,
        string? decisionNote = null,
        CancellationToken ct = default)
    {
        var repo = scopeServices.GetRequiredService<IApprovalRequestRepository>();
        var current = await repo.GetByIdAsync(ApprovalId.From(approvalId), ct)
            ?? throw new InvalidOperationException("Approval not found.");
        return await scopeServices.GetRequiredService<ISender>().Send(
            new DecideApprovalCommand(approvalId, action, current.RowVersion, current.PayloadHash, editedArgsJson, decisionNote),
            ct);
    }

    private static async Task<Result<DecideApprovalOutcomeDto>> ReauthorizeLatestAsync(
        IServiceProvider scopeServices,
        Guid approvalId,
        CancellationToken ct = default)
    {
        var repo = scopeServices.GetRequiredService<IApprovalRequestRepository>();
        var current = await repo.GetByIdAsync(ApprovalId.From(approvalId), ct)
            ?? throw new InvalidOperationException("Approval not found.");
        return await scopeServices.GetRequiredService<ISender>().Send(
            new ReauthorizeApprovalCommand(approvalId, current.RowVersion, current.PayloadHash),
            ct);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class MutableUserContext : ICurrentUserAccessor, IUserTokenAccessor
    {
        private AuthenticatedUser? _user;
        private string? _token;

        public void Set(string subject, IReadOnlyList<HemouRole> roles, string token)
        {
            _user = new AuthenticatedUser(subject, $"{subject}@hemou.local", subject, roles, []);
            _token = token;
        }

        public string? GetCurrentUserSubject() => _user?.Subject;
        public AuthenticatedUser? GetCurrentUser() => _user;
        public AuthenticatedUser GetRequiredUser() => _user ?? throw new InvalidOperationException("No user set.");
        public string? GetAccessToken() => _token;
    }

    private sealed class AllowAllDocumentAclChecker : IDocumentAclChecker
    {
        public Task<bool> HasAccessToAllAsync(
            IReadOnlyCollection<Guid> documentIds,
            IReadOnlyCollection<string> callerPrincipals,
            CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class DropResponseHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _ = await base.SendAsync(request, cancellationToken);
            throw new HttpRequestException("Simulated lost HTTP response after remote mutation.");
        }
    }

    private sealed class DelayHandler(TimeSpan delay, HttpMessageHandler inner, Action? onSend = null) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onSend?.Invoke();
            await Task.Delay(delay, cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class AlwaysStatusHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode));
    }

    private sealed class SequenceStatusHandler(IReadOnlyList<HttpResponseMessage> responses) : HttpMessageHandler
    {
        private int _index;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var idx = Math.Min(_index++, responses.Count - 1);
            return Task.FromResult(responses[idx]);
        }
    }

    private sealed class FixedTokenExchangeStrategy(string token) : IUserTokenExchangeStrategy
    {
        public Task<Result<string>> ResolveTokenAsync(string incomingAccessToken, string targetAudience, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(token));
    }

    public sealed class SpyAuditHandler : INotificationHandler<ApprovalDecisionAudited>
    {
        public List<ApprovalDecisionAudited> Events { get; } = [];

        public ValueTask Handle(ApprovalDecisionAudited notification, CancellationToken cancellationToken)
        {
            Events.Add(notification);
            return ValueTask.CompletedTask;
        }
    }

    public sealed class SpyDomainEventHandler : INotificationHandler<Hemou.Application.Common.DomainEventNotification>
    {
        public List<IDomainEvent> Events { get; } = [];

        public ValueTask Handle(Hemou.Application.Common.DomainEventNotification notification, CancellationToken cancellationToken)
        {
            Events.Add(notification.DomainEvent);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AdvanceableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public void SetUtcNow(DateTimeOffset value) => _utcNow = value;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class ClockAdvancingTokenExchangeStrategy(string token, Action onResolve) : IUserTokenExchangeStrategy
    {
        public Task<Result<string>> ResolveTokenAsync(string incomingAccessToken, string targetAudience, CancellationToken cancellationToken = default)
        {
            onResolve();
            return Task.FromResult(Result.Success(token));
        }
    }

    private sealed class BlockingPostHandler(
        HttpMessageHandler inner,
        TaskCompletionSource postStarted,
        TaskCompletionSource releasePost) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                postStarted.TrySetResult();
                await releasePost.Task.WaitAsync(cancellationToken);
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class SingleSlotLosingFirstLeaseProvider : IApprovalDispatchLeaseProvider
    {
        private readonly SemaphoreSlim _slot = new(1, 1);
        private int _acquireCount;
        private volatile bool _firstLeaseUnusable;

        public int AcquireCount => Volatile.Read(ref _acquireCount);

        public void MarkFirstLeaseUnusable() => _firstLeaseUnusable = true;

        public Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
            ApprovalId approvalId,
            CancellationToken cancellationToken = default)
        {
            if (!_slot.Wait(0))
                return Task.FromResult(ApprovalDispatchLeaseAcquisitionResult.CapacityExhausted());

            var attempt = Interlocked.Increment(ref _acquireCount);
            return Task.FromResult(ApprovalDispatchLeaseAcquisitionResult.Acquired(
                new SingleSlotLease(_slot, () => attempt == 1 && _firstLeaseUnusable)));
        }

        private sealed class SingleSlotLease(SemaphoreSlim slot, Func<bool> isUnusable) : IApprovalDispatchLease
        {
            private int _disposed;

            public CancellationToken LeaseLostToken => CancellationToken.None;

            public Task<bool> VerifyStillHeldAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(Volatile.Read(ref _disposed) == 0 && !isUnusable());

            public ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                    slot.Release();
                return ValueTask.CompletedTask;
            }
        }
    }
}
