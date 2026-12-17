using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Hemou.Api.Tests;

public sealed class ApprovalLeaseStatusMappingTests
{
    [Theory]
    [InlineData(ApprovalDispatchLeaseStatus.CapacityExhausted, HttpStatusCode.ServiceUnavailable, "workflow.dispatch_capacity_exhausted")]
    [InlineData(ApprovalDispatchLeaseStatus.AlreadyDispatched, HttpStatusCode.Conflict, "workflow.dispatch_in_progress")]
    public async Task DecideApprovalEndpoint_MapsLeaseStatus_ToExpectedHttpStatusAndCode(
        ApprovalDispatchLeaseStatus leaseStatus,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        var approval = CreatePendingApproval();

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IApprovalRequestRepository>();
                services.RemoveAll<IApprovalDispatchLeaseProvider>();
                services.RemoveAll<IDocumentAclChecker>();
                services.RemoveAll<IWriteToolExecutor>();
                services.AddSingleton<IApprovalRequestRepository>(new SingleApprovalRepository(approval));
                services.AddSingleton<IApprovalDispatchLeaseProvider>(new FixedStatusLeaseProvider(leaseStatus));
                services.AddSingleton<IDocumentAclChecker>(new AllowAllAclChecker());
                services.AddSingleton<IWriteToolExecutor>(new MatchingDiffWriteToolExecutor(approval.Diff));
            });
        });

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueApproverToken("approver-1", "changerequests:read changerequests:write"));

        using var response = await client.PostAsJsonAsync(
            $"/api/approvals/{approval.Id.Value}/decision",
            new
            {
                Action = ApprovalDecisionAction.Approve,
                ExpectedRowVersion = approval.RowVersion,
                ExpectedPayloadHash = approval.PayloadHash,
                DecisionNote = "Lease status check"
            });

        Assert.Equal(expectedStatus, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(ApprovalDispatchLeaseStatus.CapacityExhausted, HttpStatusCode.ServiceUnavailable, "workflow.dispatch_capacity_exhausted")]
    [InlineData(ApprovalDispatchLeaseStatus.AlreadyDispatched, HttpStatusCode.Conflict, "workflow.dispatch_in_progress")]
    public async Task ReauthorizeApprovalEndpoint_MapsLeaseStatus_ToExpectedHttpStatusAndCode(
        ApprovalDispatchLeaseStatus leaseStatus,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        var approval = CreateAwaitingReauthorizationApproval();

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IApprovalRequestRepository>();
                services.RemoveAll<IApprovalDispatchLeaseProvider>();
                services.RemoveAll<IDocumentAclChecker>();
                services.AddSingleton<IApprovalRequestRepository>(new SingleApprovalRepository(approval));
                services.AddSingleton<IApprovalDispatchLeaseProvider>(new FixedStatusLeaseProvider(leaseStatus));
                services.AddSingleton<IDocumentAclChecker>(new AllowAllAclChecker());
            });
        });

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueApproverToken("approver-1", "changerequests:read changerequests:write"));

        using var response = await client.PostAsJsonAsync(
            $"/api/approvals/{approval.Id.Value}/reauthorize",
            new
            {
                ExpectedRowVersion = approval.RowVersion,
                ExpectedPayloadHash = approval.PayloadHash
            });

        Assert.Equal(expectedStatus, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"action":null,"expectedRowVersion":0,"expectedPayloadHash":"ignored"}""")]
    [InlineData("""{"action":99,"expectedRowVersion":0,"expectedPayloadHash":"ignored"}""")]
    public async Task DecideApprovalEndpoint_RejectsOmittedOrUndefinedAction_With400_AndNeverExecutesWriteTool(string rawJsonBody)
    {
        var approval = CreatePendingApproval();
        var executor = new CountingWriteToolExecutor(approval.Diff);

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IApprovalRequestRepository>();
                services.RemoveAll<IDocumentAclChecker>();
                services.RemoveAll<IWriteToolExecutor>();
                services.AddSingleton<IApprovalRequestRepository>(new SingleApprovalRepository(approval));
                services.AddSingleton<IDocumentAclChecker>(new AllowAllAclChecker());
                services.AddSingleton<IWriteToolExecutor>(executor);
            });
        });

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueApproverToken("approver-1", "changerequests:read changerequests:write"));

        var body = rawJsonBody
            .Replace("\"expectedRowVersion\":0", $"\"expectedRowVersion\":{approval.RowVersion}", StringComparison.Ordinal)
            .Replace("\"ignored\"", JsonSerializer.Serialize(approval.PayloadHash), StringComparison.Ordinal);

        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"/api/approvals/{approval.Id.Value}/decision", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, executor.ExecuteCalls);
        Assert.Equal(0, executor.BuildDiffCalls);
        Assert.Equal(ApprovalStatus.Pending, approval.Status);

        // Handler also fails closed when invoked directly via Mediator with an undefined enum value.
        using var scope = factory.Services.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var handlerResult = await mediator.Send(new DecideApprovalCommand(
            approval.Id.Value,
            (ApprovalDecisionAction)99,
            approval.RowVersion,
            approval.PayloadHash));
        Assert.True(handlerResult.IsFailure);
        Assert.Equal("workflow.invalid_action", handlerResult.Error.Code);
        Assert.Equal(ApprovalStatus.Pending, approval.Status);
    }

    private static ApprovalRequest CreatePendingApproval()
    {
        var now = DateTimeOffset.UtcNow;
        var argsJson = """{"assetTag":"P-101","title":"Test CR","summary":"Testing lease HTTP mapping"}""";
        var diff = new ActionDiff("{}", argsJson, argsJson, null);
        var payloadHash = PayloadHasher.ComputeSha256Hex("create_change_request", "P-101", argsJson);
        return ApprovalRequest.Create(
            WorkflowRunId.New(),
            "create_change_request",
            "P-101",
            diff,
            [],
            new Principal(PrincipalKind.User, "engineer-1"),
            IdempotencyKey.New(),
            payloadHash,
            now.AddHours(1),
            now);
    }

    private static ApprovalRequest CreateAwaitingReauthorizationApproval()
    {
        var approval = CreatePendingApproval();
        var now = DateTimeOffset.UtcNow;
        approval.ClaimForExecution(
            new Principal(PrincipalKind.User, "approver-1"),
            currentTargetVersionETag: null,
            enforceSeparationOfDuties: true,
            decisionNote: "Approved",
            utcNow: now);
        approval.PauseForReauthorization("Paused for reauth", now);
        return approval;
    }

    private static string IssueApproverToken(string subject, string scope)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new("sub", subject),
            new("preferred_username", subject),
            new("name", subject),
            new("email", $"{subject}@hemou.local"),
            new("scope", scope),
            new("realm_access", JsonSerializer.Serialize(new { roles = new[] { "Approver" } }), JsonClaimValueTypes.Json)
        };

        var credentials = new SigningCredentials(TestJwtTokenIssuer.SecurityKey, SecurityAlgorithms.RsaSha256);
        var token = new JwtSecurityToken(
            issuer: TestJwtTokenIssuer.Issuer,
            audience: TestJwtTokenIssuer.Audience,
            claims: claims,
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(15),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class FixedStatusLeaseProvider(ApprovalDispatchLeaseStatus status) : IApprovalDispatchLeaseProvider
    {
        public Task<ApprovalDispatchLeaseAcquisitionResult> TryAcquireAsync(
            ApprovalId approvalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApprovalDispatchLeaseAcquisitionResult(status, null));
    }

    private sealed class SingleApprovalRepository(ApprovalRequest approval) : IApprovalRequestRepository
    {
        public Task<ApprovalRequest?> GetByIdAsync(ApprovalId id, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == approval.Id ? approval : null);

        public Task<IReadOnlyList<ApprovalRequest>> ListByStatusAsync(ApprovalStatus status, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>(approval.Status == status ? [approval] : []);

        public Task<IReadOnlyList<ApprovalRequest>> ListTransitionedSinceAsync(
            DateTimeOffset cursorUtc,
            Guid cursorId,
            int batchSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>([]);

        public Task AddAsync(ApprovalRequest request, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> TryClaimAsync(ApprovalRequest request, int expectedRowVersion, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task UpdateAsync(ApprovalRequest request, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class AllowAllAclChecker : IDocumentAclChecker
    {
        public Task<bool> HasAccessToAllAsync(
            IReadOnlyCollection<Guid> documentIds,
            IReadOnlyCollection<string> callerPrincipals,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    private sealed class MatchingDiffWriteToolExecutor(ActionDiff diff) : IWriteToolExecutor
    {
        public Task<Result<ActionDiff>> BuildDiffAsync(
            string toolName,
            string validatedArgsJson,
            string resolvedUserToken,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(diff));

        public Task<Result<WriteToolExecutionResult>> ExecuteApprovedAsync(
            ApprovalRequest approval,
            string resolvedUserToken,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Should not execute when lease was not acquired.");
    }

    private sealed class CountingWriteToolExecutor(ActionDiff diff) : IWriteToolExecutor
    {
        public int BuildDiffCalls { get; private set; }
        public int ExecuteCalls { get; private set; }

        public Task<Result<ActionDiff>> BuildDiffAsync(
            string toolName,
            string validatedArgsJson,
            string resolvedUserToken,
            CancellationToken cancellationToken = default)
        {
            BuildDiffCalls++;
            return Task.FromResult(Result.Success(diff));
        }

        public Task<Result<WriteToolExecutionResult>> ExecuteApprovedAsync(
            ApprovalRequest approval,
            string resolvedUserToken,
            CancellationToken cancellationToken = default)
        {
            ExecuteCalls++;
            throw new NotSupportedException("Write tool must never execute for invalid approval actions.");
        }
    }
}
