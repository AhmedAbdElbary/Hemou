using System.Text.Json;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Workflow;

public sealed class StartWorkflowHandler(
    IToolRegistry toolRegistry,
    IToolArgumentValidator argumentValidator,
    IToolsSettingsProvider toolsSettingsProvider,
    IWorkflowsSettingsProvider workflowsSettingsProvider,
    IUserTokenExchangeStrategy tokenExchangeStrategy,
    IWriteToolExecutor writeToolExecutor,
    IWorkflowRunner workflowRunner,
    IWorkflowRunRepository workflowRunRepository,
    IApprovalRequestRepository approvalRequestRepository,
    ICurrentUserAccessor currentUserAccessor,
    IUserTokenAccessor userTokenAccessor,
    IUnitOfWork unitOfWork,
    IApprovalEventBroadcaster broadcaster)
    : ICommandHandler<StartWorkflowCommand, Result<ApprovalDetailDto>>
{
    public async ValueTask<Result<ApprovalDetailDto>> Handle(
        StartWorkflowCommand command,
        CancellationToken cancellationToken)
    {
        var definition = toolRegistry.Get(command.ToolName);
        if (definition is null)
        {
            return Result.Failure<ApprovalDetailDto>(new DomainError(
                "workflow.unknown_tool",
                $"Tool '{command.ToolName}' is not registered."));
        }

        if (definition.Classification != ToolClassification.Write)
        {
            return Result.Failure<ApprovalDetailDto>(new DomainError(
                "workflow.not_a_write_tool",
                $"Tool '{definition.Name}' is not a write tool."));
        }

        var toolsSettings = toolsSettingsProvider.GetSettings();
        if (!toolsSettings.IsEnabled(definition.Name))
        {
            return Result.Failure<ApprovalDetailDto>(new DomainError(
                "workflow.tool_disabled",
                $"Tool '{definition.Name}' is disabled."));
        }

        var validation = argumentValidator.Validate(definition.ParametersSchemaJson, command.ArgumentsJson);
        if (validation.IsFailure)
            return Result.Failure<ApprovalDetailDto>(validation.Error);

        var userToken = userTokenAccessor.GetAccessToken();
        if (string.IsNullOrWhiteSpace(userToken))
        {
            return Result.Failure<ApprovalDetailDto>(new DomainError(
                "workflow.missing_user_token",
                "User bearer token is required to draft a workflow action."));
        }

        var tokenResult = await tokenExchangeStrategy.ResolveTokenAsync(
            userToken,
            toolsSettings.TargetAudience,
            cancellationToken);

        if (tokenResult.IsFailure)
            return Result.Failure<ApprovalDetailDto>(tokenResult.Error);

        var diffResult = await writeToolExecutor.BuildDiffAsync(
            definition.Name,
            command.ArgumentsJson,
            tokenResult.Value,
            cancellationToken);

        if (diffResult.IsFailure)
            return Result.Failure<ApprovalDetailDto>(diffResult.Error);

        var diff = diffResult.Value;
        var targetResource = ExtractTargetResource(command.ArgumentsJson);
        var payloadHash = PayloadHasher.ComputeSha256Hex(
            definition.Name,
            targetResource,
            diff.FinalValidatedArgsJson);

        var userSub = currentUserAccessor.GetCurrentUserSubject() ?? "anonymous";
        var requesterPrincipal = new Principal(PrincipalKind.User, userSub);
        var wfSettings = workflowsSettingsProvider.GetSettings();
        var now = DateTimeOffset.UtcNow;

        var run = WorkflowRun.Start(command.ConversationId, requesterPrincipal, command.InvolvedDocumentIds, now);
        var step = run.AddStep($"draft:{definition.Name}", "{}", wfSettings.MaxStepsPerRun, now);

        var checkpoint = await workflowRunner.RunDraftStepAndCheckpointAsync(
            run.Id,
            definition.Name,
            targetResource,
            diff.FinalValidatedArgsJson,
            cancellationToken);

        run.CompleteStep(step.Ordinal, WorkflowStepStatus.Completed, checkpoint.StepSummaryJson, now);

        var approval = ApprovalRequest.Create(
            run.Id,
            definition.Name,
            targetResource,
            diff,
            command.InvolvedDocumentIds,
            requesterPrincipal,
            IdempotencyKey.New(),
            payloadHash,
            now.AddMinutes(wfSettings.ApprovalExpiryMinutes),
            now);

        run.PauseForApproval(approval.Id, definition.Name, targetResource, checkpoint.CheckpointState, now);

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            await workflowRunRepository.AddAsync(run, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await approvalRequestRepository.AddAsync(approval, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
        return Result.Success(ApprovalDtoMapper.ToDetailDto(approval));
    }

    private static string ExtractTargetResource(string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var root = doc.RootElement;

        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
            return idEl.GetString()!.Trim();

        if (root.TryGetProperty("assetTag", out var tagEl) && tagEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tagEl.GetString()))
            return tagEl.GetString()!.Trim();

        return "new";
    }
}
