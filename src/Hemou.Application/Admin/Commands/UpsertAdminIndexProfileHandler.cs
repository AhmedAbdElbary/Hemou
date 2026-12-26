using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpsertAdminIndexProfileHandler(
    IAdminConfigurationRepository repository,
    IAdminParserCatalog parserCatalog,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox,
    IAdminConfigurationReadStore? readStore = null,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    : ICommandHandler<UpsertAdminIndexProfileCommand, Result<AdminIndexProfileDto>>
{
    public async ValueTask<Result<AdminIndexProfileDto>> Handle(
        UpsertAdminIndexProfileCommand command,
        CancellationToken cancellationToken)
    {
        var req = command.Request;
        if (string.IsNullOrWhiteSpace(command.Name) ||
            string.IsNullOrWhiteSpace(req.EmbeddingModel) ||
            req.EmbeddingDimensions is < 64 or > 4096 ||
            req.TargetTokens <= 0 ||
            req.MaxTokens < req.TargetTokens ||
            req.OverlapTokens < 0 ||
            req.OverlapTokens >= req.TargetTokens)
        {
            return Result.Failure<AdminIndexProfileDto>(new DomainError(
                "admin.invalid_index_profile",
                "Invalid index profile token/dimension parameters."));
        }

        var expectedDims = parserCatalog.GetExpectedDimensionsForModel(req.EmbeddingModel);
        if (expectedDims.HasValue && expectedDims.Value != req.EmbeddingDimensions)
        {
            return Result.Failure<AdminIndexProfileDto>(new DomainError(
                "admin.embedding_dimension_mismatch",
                $"Embedding model '{req.EmbeddingModel}' requires {expectedDims.Value} dimensions, got {req.EmbeddingDimensions}."));
        }

        if (!string.IsNullOrWhiteSpace(req.EmbeddingProviderId) && readStore is not null)
        {
            var providers = await readStore.ListAiProvidersAsync(cancellationToken);
            var boundProvider = providers.FirstOrDefault(p =>
                string.Equals(p.Id, req.EmbeddingProviderId, StringComparison.Ordinal));
            if (boundProvider is not null &&
                boundProvider.EmbeddingDimensions.HasValue &&
                boundProvider.EmbeddingDimensions.Value != req.EmbeddingDimensions)
            {
                return Result.Failure<AdminIndexProfileDto>(new DomainError(
                    "admin.embedding_dimension_mismatch",
                    $"Embedding provider '{boundProvider.Id}' declares {boundProvider.EmbeddingDimensions.Value} dimensions, but profile requires {req.EmbeddingDimensions}."));
            }
        }

        var trimmedName = command.Name.Trim();
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertIndexProfileAsync(trimmedName, req, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminIndexProfileUpserted",
                $"index-profile:{trimmedName}",
                changed,
                0));

            await unitOfWork.CommitAsync(cancellationToken);
            if (snapshotProvider is not null)
                await snapshotProvider.RefreshAsync(cancellationToken);

            return Result.Success(dto);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
