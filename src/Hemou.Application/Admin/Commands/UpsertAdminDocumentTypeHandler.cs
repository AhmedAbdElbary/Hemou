using System.Diagnostics;
using System.Text.RegularExpressions;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpsertAdminDocumentTypeHandler(
    IAdminConfigurationRepository repository,
    IAdminConfigurationSnapshotProvider snapshotProvider,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox)
    : ICommandHandler<UpsertAdminDocumentTypeCommand, Result<AdminDocumentTypeDto>>
{
    public async ValueTask<Result<AdminDocumentTypeDto>> Handle(
        UpsertAdminDocumentTypeCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Name) || command.Name.Length > 64)
        {
            return Result.Failure<AdminDocumentTypeDto>(new DomainError(
                "admin.invalid_document_type",
                "Document type name is required (<= 64 chars)."));
        }

        var seenFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in command.Request.Fields ?? [])
        {
            if (string.IsNullOrWhiteSpace(field.Name) ||
                Document.ForbiddenMetadataKeys.Contains(field.Name) ||
                !seenFields.Add(field.Name))
            {
                return Result.Failure<AdminDocumentTypeDto>(new DomainError(
                    "admin.invalid_field_schema",
                    $"Invalid or duplicate field name '{field.Name}'."));
            }

            if (!string.IsNullOrWhiteSpace(field.ValidatorKey) && !FieldSchemaKeys.IsKnownValidatorKey(field.ValidatorKey))
            {
                return Result.Failure<AdminDocumentTypeDto>(new DomainError(
                    "admin.invalid_field_schema",
                    $"Unknown validatorKey '{field.ValidatorKey}' on field '{field.Name}'."));
            }

            if (!string.IsNullOrWhiteSpace(field.NormalizerKey) && !FieldSchemaKeys.IsKnownNormalizerKey(field.NormalizerKey))
            {
                return Result.Failure<AdminDocumentTypeDto>(new DomainError(
                    "admin.invalid_field_schema",
                    $"Unknown normalizerKey '{field.NormalizerKey}' on field '{field.Name}'."));
            }

            if (field.ValidationRegex is not null)
            {
                if (field.ValidationRegex.Length > 256)
                {
                    return Result.Failure<AdminDocumentTypeDto>(new DomainError(
                        "admin.invalid_regex",
                        $"validationRegex on field '{field.Name}' exceeds maximum length of 256 characters."));
                }

                if (field.ValidationRegex.Length > 0)
                {
                    try
                    {
                        _ = new Regex(field.ValidationRegex, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
                    }
                    catch (ArgumentException)
                    {
                        return Result.Failure<AdminDocumentTypeDto>(new DomainError(
                            "admin.invalid_regex",
                            $"Invalid validationRegex on field '{field.Name}'."));
                    }
                }
            }
        }

        var trimmedName = command.Name.Trim();
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertDocumentTypeAsync(trimmedName, command.Request, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminDocumentTypeUpserted",
                $"document-type:{trimmedName}",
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
