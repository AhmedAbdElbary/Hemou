using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpsertAdminFormatHandler(
    IAdminConfigurationRepository repository,
    IAdminConfigurationReadStore readStore,
    IAdminParserCatalog parserCatalog,
    IAdminConfigurationSnapshotProvider snapshotProvider,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox)
    : ICommandHandler<UpsertAdminFormatCommand, Result<AdminFormatDto>>
{
    public async ValueTask<Result<AdminFormatDto>> Handle(UpsertAdminFormatCommand command, CancellationToken cancellationToken)
    {
        var req = command.Request;
        if (string.IsNullOrWhiteSpace(command.Name) ||
            req.Extensions is null || req.Extensions.Count == 0 ||
            req.Extensions.Any(e => string.IsNullOrWhiteSpace(e) || !e.Trim().StartsWith('.')) ||
            req.MimeTypes is null || req.MimeTypes.Count == 0 ||
            (req.MaxBytes is <= 0))
        {
            return Result.Failure<AdminFormatDto>(new DomainError(
                "admin.invalid_format",
                "Valid format name, dot-prefixed extensions, mimeTypes, and positive maxBytes are required."));
        }

        var trimmedName = command.Name.Trim();
        if (req.Enabled && (string.IsNullOrWhiteSpace(req.ParserName) || !parserCatalog.IsKnownParser(req.ParserName)))
        {
            return Result.Failure<AdminFormatDto>(new DomainError(
                "admin.unknown_parser",
                $"Parser '{req.ParserName}' is not registered."));
        }

        // Reject duplicate extensions claimed by a different enabled format
        var existingFormats = await readStore.ListFormatsAsync(cancellationToken);
        var normalizedIncoming = req.Extensions.Select(e => e.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        foreach (var other in existingFormats)
        {
            if (string.Equals(other.Name, trimmedName, StringComparison.OrdinalIgnoreCase) || !other.Enabled)
                continue;

            var collision = other.Extensions
                .Select(e => e.Trim().ToLowerInvariant())
                .FirstOrDefault(normalizedIncoming.Contains);
            if (collision is not null)
            {
                return Result.Failure<AdminFormatDto>(new DomainError(
                    "admin.duplicate_extension",
                    $"Extension '{collision}' is already claimed by format '{other.Name}'."));
            }
        }

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertFormatAsync(trimmedName, req, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminFormatUpserted",
                $"format:{trimmedName}",
                changed,
                0));

            await unitOfWork.CommitAsync(cancellationToken);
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
