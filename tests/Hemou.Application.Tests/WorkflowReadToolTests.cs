using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Identity;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Workflow;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hemou.Application.Tests;

public sealed class WorkflowReadToolTests
{
    [Fact]
    public async Task InvokeReadTool_WriteToolRejected_BeforeAnyHttpExecution()
    {
        var executor = new CountingExecutor("create_work_order");
        var handler = CreateHandler(executor: executor);

        var result = await handler.Handle(
            new InvokeReadToolCommand("create_work_order", """{"assetTag":"P-101","title":"Test"}"""),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("workflow.write_tool_forbidden", result.Error.Code);
        Assert.Equal(0, executor.CallCount);
    }

    [Fact]
    public async Task InvokeReadTool_InvalidSchemaArgsRejected_BeforeAnyHttpExecution()
    {
        var executor = new CountingExecutor("get_asset_details");
        var handler = CreateHandler(executor: executor);

        var result = await handler.Handle(
            new InvokeReadToolCommand("get_asset_details", """{"wrongProp":"P-101"}"""),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("workflow.invalid_arguments", result.Error.Code);
        Assert.Equal(0, executor.CallCount);
    }

    [Fact]
    public async Task InvokeReadTool_UnknownToolRejected_BeforeAnyHttpExecution()
    {
        var executor = new CountingExecutor("get_asset_details");
        var handler = CreateHandler(executor: executor);

        var result = await handler.Handle(
            new InvokeReadToolCommand("drop_database", """{}"""),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("workflow.unknown_tool", result.Error.Code);
        Assert.Equal(0, executor.CallCount);
    }

    [Fact]
    public async Task InvokeReadTool_RateLimitExceeded_RejectedBeforeAnyHttpExecution()
    {
        var executor = new CountingExecutor("get_asset_details");
        var handler = CreateHandler(executor: executor, rateLimitPerMinute: 2);

        for (var i = 0; i < 2; i++)
        {
            var ok = await handler.Handle(
                new InvokeReadToolCommand("get_asset_details", """{"tag":"P-101"}"""),
                CancellationToken.None);
            Assert.True(ok.IsSuccess);
        }

        var blocked = await handler.Handle(
            new InvokeReadToolCommand("get_asset_details", """{"tag":"P-101"}"""),
            CancellationToken.None);

        Assert.True(blocked.IsFailure);
        Assert.Equal("workflow.rate_limit_exceeded", blocked.Error.Code);
        Assert.Equal(2, executor.CallCount);
    }

    [Fact]
    public async Task InvokeReadTool_TimeoutEnforced_ReturnsTimeoutFailure()
    {
        var executor = new CountingExecutor("get_asset_details", delay: TimeSpan.FromSeconds(3));
        var handler = CreateHandler(executor: executor, timeoutSeconds: 1);

        var result = await handler.Handle(
            new InvokeReadToolCommand("get_asset_details", """{"tag":"P-101"}"""),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("workflow.timeout", result.Error.Code);
    }

    [Fact]
    public async Task InvokeReadTool_Success_MarksResultUntrusted_AndPublishesRedactedAuditEvent()
    {
        var executor = new CountingExecutor("get_asset_details");
        var publisher = new CapturingPublisher();
        var handler = CreateHandler(executor: executor, publisher: publisher);

        var result = await handler.Handle(
            new InvokeReadToolCommand("get_asset_details", """{"tag":"P-101"}"""),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.IsUntrusted);
        Assert.Equal("Succeeded", result.Value.Status);

        var audit = Assert.IsType<ToolInvocationAudited>(Assert.Single(publisher.Events));
        Assert.Equal("get_asset_details", audit.ToolName);
        Assert.Equal("sub-eng-1", audit.UserSubject);
        Assert.Equal("Succeeded", audit.Status);
    }

    private static InvokeReadToolHandler CreateHandler(
        CountingExecutor executor,
        CapturingPublisher? publisher = null,
        int rateLimitPerMinute = 10,
        int timeoutSeconds = 5)
    {
        var settings = new FakeSettingsProvider(new ToolsSettings(
            "http://localhost:5050",
            timeoutSeconds,
            rateLimitPerMinute,
            [],
            "PassThrough",
            "hemou-api"));

        return new InvokeReadToolHandler(
            new InMemoryToolRegistry(settings),
            new JsonSchemaToolArgumentValidator(),
            new SlidingWindowUserToolRateLimiter(settings),
            settings,
            new PassThroughTokenExchangeStrategy(),
            [executor],
            new FakeCurrentUserAccessor(),
            new FakeUserTokenAccessor(),
            publisher ?? new CapturingPublisher(),
            NullLogger<InvokeReadToolHandler>.Instance);
    }

    private sealed class FakeSettingsProvider(ToolsSettings settings) : IToolsSettingsProvider
    {
        public ToolsSettings GetSettings() => settings;
    }

    private sealed class FakeCurrentUserAccessor : ICurrentUserAccessor
    {
        private readonly AuthenticatedUser _user = new("sub-eng-1", "Engineer", "eng@hemou.local", [HemouRole.Engineer], ["engineering"]);
        public string? GetCurrentUserSubject() => _user.Subject;
        public AuthenticatedUser? GetCurrentUser() => _user;
        public AuthenticatedUser GetRequiredUser() => _user;
    }

    private sealed class FakeUserTokenAccessor : IUserTokenAccessor
    {
        public string? GetAccessToken() => "user-jwt-secret-token";
    }

    private sealed class CapturingPublisher : IPublisher
    {
        public List<object> Events { get; } = [];
        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            Events.Add(notification!);
            return ValueTask.CompletedTask;
        }

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
        {
            Events.Add(notification);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CountingExecutor(string toolName, TimeSpan? delay = null) : IReadToolExecutor
    {
        public int CallCount { get; private set; }
        public string ToolName { get; } = toolName;

        public async Task<Result<string>> ExecuteAsync(
            string argumentsJson,
            string resolvedBearerToken,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (delay.HasValue)
                await Task.Delay(delay.Value, cancellationToken);
            return Result.Success("""{"tag":"P-101","status":"Running"}""");
        }
    }
}
