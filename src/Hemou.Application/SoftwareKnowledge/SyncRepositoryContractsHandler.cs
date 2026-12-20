using Hemou.Application.Common;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class SyncRepositoryContractsHandler(
    IApiContractRepository contractRepository,
    IContractSnapshotBundleProvider bundleProvider,
    IEnumerable<IApiContractParser> parsers,
    IIntegrationEventOutbox outbox,
    ILogger<SyncRepositoryContractsHandler> logger)
    : ICommandHandler<SyncRepositoryContractsCommand, Result<SyncRepositoryContractsOutcome>>
{
    public async ValueTask<Result<SyncRepositoryContractsOutcome>> Handle(
        SyncRepositoryContractsCommand command,
        CancellationToken cancellationToken)
    {
        var repositoryId = RepoId.From(command.RepositoryId);
        var commitSha = CommitSha.Parse(command.CommitSha);
        var acl = AccessControlList.Create(command.AllowedPrincipals.Select(Principal.Parse));
        var sortedPrincipals = command.AllowedPrincipals.Order(StringComparer.Ordinal).ToArray();
        var now = DateTimeOffset.UtcNow;

        var existing = await contractRepository.ListByRepositoryAsync(repositoryId, cancellationToken);
        var existingByPath = existing.ToDictionary(c => c.RelativePath.Value, StringComparer.Ordinal);

        var aclUpdatedIds = existing
            .Where(c => c.ApplyRepositoryAcl(acl, command.AclVersion, now))
            .Select(c => c.Id.Value)
            .ToArray();
        if (aclUpdatedIds.Length > 0)
        {
            outbox.Enqueue(new ApiContractAclChangedV1(
                Guid.NewGuid(),
                now,
                command.ActorPrincipal,
                command.CorrelationId,
                command.RepositoryId,
                command.RepositoryName,
                aclUpdatedIds,
                sortedPrincipals,
                command.AclVersion));
        }

        if (!command.ChangedFiles.Any(f => ApiContractFileDetector.IsCandidatePath(f.RelativePath)))
            return Result.Success(new SyncRepositoryContractsOutcome(0, 0, aclUpdatedIds.Length, 0));

        var removedCount = 0;
        foreach (var deleted in command.ChangedFiles.Where(f => f.ChangeKind == GitSyncFileChangeKind.Deleted))
        {
            if (existingByPath.Remove(deleted.RelativePath.Replace('\\', '/'), out var contract))
            {
                RemoveContract(contract, command, now);
                removedCount++;
            }
        }

        var bundle = await bundleProvider.BuildAsync(
            command.RepositoryId,
            commitSha.Value,
            command.ChangedFiles,
            cancellationToken);

        var indexedCount = 0;
        var failedCount = 0;
        foreach (var path in bundle.Paths.Order(StringComparer.Ordinal))
        {
            if (!bundle.TryGetFile(path, out var file) || file.IsSymbolicLink)
                continue;

            existingByPath.TryGetValue(path, out var contract);
            var kind = ApiContractFileDetector.Detect(path, file.Content.Span);
            if (kind is null)
            {
                if (contract is not null)
                {
                    RemoveContract(contract, command, now);
                    removedCount++;
                }

                continue;
            }

            var parser = parsers.FirstOrDefault(p => p.Kind == kind.Value);
            if (parser is null)
                continue;

            var parseResult = await ParseSafelyAsync(parser, bundle, path, cancellationToken);
            if (!parseResult.IsSuccess)
            {
                failedCount++;
                logger.LogWarning(
                    "API contract {RelativePath} in repository {RepositoryName} was not indexed ({FailureKind}): {Reason}. The last valid contract is kept.",
                    path,
                    command.RepositoryName,
                    parseResult.FailureKind,
                    parseResult.FailureReason);
                continue;
            }

            var fingerprint = DependencyFingerprint.Compute(parseResult.ResolvedFiles
                .Select(f => new KeyValuePair<string, string>(f.RelativePath, f.FileHash))
                .Prepend(new KeyValuePair<string, string>(path, file.FileHash)));

            if (contract is null)
            {
                contract = ApiContract.Create(
                    ApiContractId.New(),
                    repositoryId,
                    command.RepositoryName,
                    RelativePath.Parse(path),
                    commitSha,
                    file.FileHash,
                    fingerprint,
                    parseResult.Definition!,
                    acl,
                    command.AclVersion,
                    now);
                contractRepository.Add(contract);
            }
            else if (contract.RequiresReindex(file.FileHash, fingerprint))
            {
                contract.ReplaceDefinition(commitSha, file.FileHash, fingerprint, parseResult.Definition!, now);
            }
            else
            {
                continue;
            }

            outbox.Enqueue(BuildIndexedEvent(contract, command, sortedPrincipals, now));
            indexedCount++;
        }

        return Result.Success(new SyncRepositoryContractsOutcome(
            indexedCount,
            removedCount,
            aclUpdatedIds.Length,
            failedCount));
    }

    private static ApiContractIndexedV1 BuildIndexedEvent(
        ApiContract contract,
        SyncRepositoryContractsCommand command,
        IReadOnlyList<string> sortedPrincipals,
        DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            now,
            command.ActorPrincipal,
            command.CorrelationId,
            contract.Id.Value,
            contract.RepositoryId?.Value,
            contract.SourceName,
            contract.RelativePath.Value,
            contract.CommitSha?.Value,
            contract.Kind.ToString(),
            contract.Version.SpecVersion,
            contract.Version.DocumentVersion,
            contract.Title,
            contract.FileHash,
            contract.DependencyFingerprint.Value,
            ApiContractJsonSerializer.SerializeSecuritySchemes(contract.SecuritySchemes),
            sortedPrincipals,
            contract.AclVersion,
            contract.Operations
                .Select(o => new ApiOperationPayloadV1(
                    o.Identifier,
                    o.Kind.ToString(),
                    o.MethodOrDirection,
                    o.PathOrTopic,
                    o.Summary,
                    o.RequestSchemaJson,
                    o.ResponseSchemaJson,
                    ApiContractJsonSerializer.SerializeAuth(o.EffectiveAuth)))
                .ToArray());

    private static async Task<ApiContractParseResult> ParseSafelyAsync(
        IApiContractParser parser,
        ContractSnapshotBundle bundle,
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await parser.ParseAsync(bundle, path, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, ex.Message);
        }
    }

    private void RemoveContract(ApiContract contract, SyncRepositoryContractsCommand command, DateTimeOffset now)
    {
        contract.MarkRemoved(now);
        contractRepository.Remove(contract);
        outbox.Enqueue(new ApiContractRemovedV1(
            Guid.NewGuid(),
            now,
            command.ActorPrincipal,
            command.CorrelationId,
            contract.Id.Value,
            contract.RepositoryId?.Value,
            contract.SourceName,
            contract.RelativePath.Value,
            contract.AclVersion));
    }
}
