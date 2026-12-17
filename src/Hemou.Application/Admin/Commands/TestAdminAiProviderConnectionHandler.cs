using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class TestAdminAiProviderConnectionHandler(
    IAdminConfigurationReadStore readStore,
    IAiProviderConnectionProbe probe,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox)
    : ICommandHandler<TestAdminAiProviderConnectionCommand, Result<AdminAiProviderTestConnectionResult>>
{
    public async ValueTask<Result<AdminAiProviderTestConnectionResult>> Handle(
        TestAdminAiProviderConnectionCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Id))
        {
            return Result.Failure<AdminAiProviderTestConnectionResult>(new DomainError(
                "admin.ai_provider_not_found",
                "AI provider id is required."));
        }

        var trimmedId = command.Id.Trim();
        var providers = await readStore.ListAiProvidersAsync(cancellationToken);
        var provider = providers.FirstOrDefault(p => string.Equals(p.Id, trimmedId, StringComparison.Ordinal));
        if (provider is null)
        {
            return Result.Failure<AdminAiProviderTestConnectionResult>(new DomainError(
                "admin.ai_provider_not_found",
                $"AI provider '{trimmedId}' was not found."));
        }

        var probeResult = await probe.TestConnectionAsync(provider, cancellationToken);

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AiProviderConnectionTested",
                $"ai-provider:{trimmedId}",
                false,
                0));

            await unitOfWork.CommitAsync(cancellationToken);
            return Result.Success(probeResult);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
