using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpsertAdminAiProviderHandler(
    IAdminConfigurationRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox)
    : ICommandHandler<UpsertAdminAiProviderCommand, Result<AdminAiProviderDto>>
{
    private static readonly HashSet<string> AllowedProviders = new(StringComparer.Ordinal)
    {
        "Ollama", "AzureOpenAI", "OpenAI", "CopilotSdk"
    };

    public async ValueTask<Result<AdminAiProviderDto>> Handle(
        UpsertAdminAiProviderCommand command,
        CancellationToken cancellationToken)
    {
        var req = command.Request;
        if (string.IsNullOrWhiteSpace(command.Id) ||
            !AllowedProviders.Contains(req.Provider) ||
            !Uri.TryCreate(req.Endpoint, UriKind.Absolute, out _))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_ai_provider",
                "Invalid AI provider or endpoint URI."));
        }

        if (!string.IsNullOrWhiteSpace(req.SecretRef) &&
            (req.SecretRef.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) ||
             req.SecretRef.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
             req.SecretRef.Length > 128))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_secret_ref",
                "secretRef must be a secret key name, never a raw API key."));
        }

        var trimmedId = command.Id.Trim();
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertAiProviderAsync(trimmedId, req, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminAiProviderUpserted",
                $"ai-provider:{trimmedId}",
                changed,
                0));

            await unitOfWork.CommitAsync(cancellationToken);
            return Result.Success(dto);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
