using System.Diagnostics;
using System.Text.RegularExpressions;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Security;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed partial class UpsertAdminAiProviderHandler(
    IAdminConfigurationRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null,
    IExternalEndpointValidator? endpointValidator = null,
    IVerifiedLocalAiProviderPolicy? verifiedLocalPolicy = null)
    : ICommandHandler<UpsertAdminAiProviderCommand, Result<AdminAiProviderDto>>
{
    private static readonly HashSet<string> AllowedProviders = new(StringComparer.Ordinal)
    {
        "Ollama", "AzureOpenAI", "OpenAI", "CopilotSdk", "OpenAICompatible", "ExternalOcrHttp"
    };

    private static readonly HashSet<string> AllowedAuthSchemes = new(StringComparer.Ordinal)
    {
        "none", "bearer", "api-key", "custom-header"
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

        if (!AllowedAuthSchemes.Contains(req.AuthScheme))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_auth_scheme",
                "AuthScheme must be one of: none, bearer, api-key, custom-header."));
        }

        if (req.AuthScheme == "custom-header" &&
            (string.IsNullOrWhiteSpace(req.AuthHeaderName) ||
             req.AuthHeaderName.Any(c => char.IsWhiteSpace(c) || c == ':')))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_auth_header",
                "AuthHeaderName is required and must be a valid HTTP header name when AuthScheme is 'custom-header'."));
        }

        if (req.EmbeddingDimensions is < 64 or > 4096 ||
            req.MaxRequestsPerMinute is <= 0 ||
            req.MaxTokensPerDay is <= 0)
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_ai_provider",
                "Invalid embedding dimensions or rate/token cap values."));
        }

        if (!string.IsNullOrWhiteSpace(req.SecretRef) &&
            (!SecretRefFormatRegex().IsMatch(req.SecretRef) || req.SecretRef.Contains("..", StringComparison.Ordinal)))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_secret_ref",
                "secretRef must be a secret reference ('env:NAME' or 'file:NAME'), never a raw API key."));
        }

        if (!req.IsExternal &&
            verifiedLocalPolicy is not null &&
            !verifiedLocalPolicy.IsVerifiablyLocal(req.Provider, req.Endpoint))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.provider_not_verifiably_local",
                "Only Ollama or TesseractHttp providers on a trusted local endpoint (localhost, loopback IP, or Hemou:ExternalAi:TrustedLocalHosts) may set isExternal=false."));
        }

        if (req.IsExternal &&
            endpointValidator is not null &&
            !endpointValidator.TryValidate(req.Endpoint, out _, out var endpointError))
        {
            return Result.Failure<AdminAiProviderDto>(new DomainError(
                "admin.invalid_external_endpoint",
                endpointError ?? "External AI provider endpoint failed SSRF validation."));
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

    [GeneratedRegex("^(env|file):[A-Za-z0-9_.\\-/]{1,120}$", RegexOptions.CultureInvariant)]
    private static partial Regex SecretRefFormatRegex();
}
