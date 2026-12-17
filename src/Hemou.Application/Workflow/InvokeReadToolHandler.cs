using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Workflow;

public sealed class InvokeReadToolHandler(
    IToolRegistry toolRegistry,
    IToolArgumentValidator argumentValidator,
    IUserToolRateLimiter rateLimiter,
    IToolsSettingsProvider settingsProvider,
    IUserTokenExchangeStrategy tokenExchangeStrategy,
    IEnumerable<IReadToolExecutor> executors,
    ICurrentUserAccessor currentUserAccessor,
    IUserTokenAccessor userTokenAccessor,
    IPublisher publisher,
    ILogger<InvokeReadToolHandler> logger,
    IIntegrationEventOutbox? outbox = null)
    : ICommandHandler<InvokeReadToolCommand, Result<ToolInvocationResponseDto>>
{
    public async ValueTask<Result<ToolInvocationResponseDto>> Handle(
        InvokeReadToolCommand command,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var userSub = currentUserAccessor.GetCurrentUserSubject() ?? "anonymous";

        // 1. Unknown tool check
        var definition = toolRegistry.Get(command.ToolName);
        if (definition is null)
            return await FailAndAuditAsync(command.ToolName, userSub, "workflow.unknown_tool", $"Tool '{command.ToolName}' is not registered.", sw, cancellationToken);

        var settings = settingsProvider.GetSettings();
        if (!settings.IsEnabled(definition.Name))
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.tool_disabled", $"Tool '{definition.Name}' is disabled.", sw, cancellationToken);

        // 2. Write classification rejection (M4 is read-only)
        if (definition.Classification == ToolClassification.Write)
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.write_tool_forbidden", $"Write tool '{definition.Name}' is not permitted in M4.", sw, cancellationToken);

        // 3. JSON schema validation BEFORE any rate limit or HTTP call
        var validationResult = argumentValidator.Validate(definition.ParametersSchemaJson, command.ArgumentsJson);
        if (validationResult.IsFailure)
            return await FailAndAuditAsync(definition.Name, userSub, validationResult.Error.Code, validationResult.Error.Message, sw, cancellationToken);

        // 4. Per-user rate limit keyed by sub
        if (!rateLimiter.TryAcquire(userSub))
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.rate_limit_exceeded", "Tool rate limit exceeded for current user.", sw, cancellationToken);

        // 5. Require authenticated user token (never fall back to service account)
        var userToken = userTokenAccessor.GetAccessToken();
        if (string.IsNullOrWhiteSpace(userToken))
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.missing_user_token", "User bearer token is required to invoke tools.", sw, cancellationToken);

        var executor = executors.FirstOrDefault(e => string.Equals(e.ToolName, definition.Name, StringComparison.OrdinalIgnoreCase));
        if (executor is null)
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.executor_missing", $"No executor registered for tool '{definition.Name}'.", sw, cancellationToken);

        // 6. Enforce timeout around both token exchange and upstream execution
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        try
        {
            var tokenResult = await tokenExchangeStrategy.ResolveTokenAsync(userToken, settings.TargetAudience, timeoutCts.Token);
            if (tokenResult.IsFailure)
                return await FailAndAuditAsync(definition.Name, userSub, tokenResult.Error.Code, tokenResult.Error.Message, sw, cancellationToken);

            var execResult = await executor.ExecuteAsync(command.ArgumentsJson, tokenResult.Value, timeoutCts.Token);
            if (execResult.IsFailure)
                return await FailAndAuditAsync(definition.Name, userSub, execResult.Error.Code, execResult.Error.Message, sw, cancellationToken);

            sw.Stop();
            var domainResult = new ToolInvocationResult(definition.Name, execResult.Value, "Succeeded", IsUntrusted: true);
            await PublishAuditAsync(definition.Name, userSub, domainResult.Status, sw.ElapsedMilliseconds, cancellationToken);

            return Result.Success(new ToolInvocationResponseDto(
                domainResult.ToolName,
                domainResult.Content,
                domainResult.Status,
                domainResult.IsUntrusted,
                sw.ElapsedMilliseconds));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.timeout", $"Tool '{definition.Name}' timed out after {settings.TimeoutSeconds}s.", sw, cancellationToken);
        }
        catch (HttpRequestException)
        {
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.upstream_error", $"Tool '{definition.Name}' failed due to an upstream HTTP error.", sw, cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return await FailAndAuditAsync(definition.Name, userSub, "workflow.upstream_error", $"Tool '{definition.Name}' received an invalid upstream JSON response.", sw, cancellationToken);
        }
    }

    private async Task<Result<ToolInvocationResponseDto>> FailAndAuditAsync(
        string toolName,
        string userSub,
        string errorCode,
        string errorMessage,
        Stopwatch sw,
        CancellationToken cancellationToken)
    {
        sw.Stop();
        logger.LogWarning(
            "Tool invocation rejected or failed: Tool={ToolName} User={UserSubject} ErrorCode={ErrorCode} DurationMs={DurationMs}",
            toolName,
            userSub,
            errorCode,
            sw.ElapsedMilliseconds);

        await PublishAuditAsync(toolName, userSub, errorCode, sw.ElapsedMilliseconds, cancellationToken);
        return Result.Failure<ToolInvocationResponseDto>(new DomainError(errorCode, errorMessage));
    }

    private async Task PublishAuditAsync(
        string toolName,
        string userSub,
        string status,
        long durationMs,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await publisher.Publish(
            new ToolInvocationAudited(toolName, userSub, status, durationMs, now),
            cancellationToken);

        if (outbox is not null)
        {
            var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D");
            await outbox.PersistImmediateAsync(
                new ReadToolInvokedV1(
                    Guid.NewGuid(),
                    now,
                    correlationId,
                    userSub,
                    toolName,
                    status,
                    durationMs),
                cancellationToken);
        }
    }
}
