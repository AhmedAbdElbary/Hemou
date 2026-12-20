using System.Text;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class SyncRepositoryHandler(
    ICodeRepositoryConfigProvider configProvider,
    IRepositoryStore repositoryStore,
    ICodeUnitRepository codeUnitRepository,
    IGitSyncService gitSyncService,
    ICodeSnapshotStore snapshotStore,
    ICodeSnapshotCatalog snapshotCatalog,
    IAstCodeParserRegistry parserRegistry,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    IIndexProfileProvider? indexProfileProvider = null,
    ISender? sender = null)
    : ICommandHandler<SyncRepositoryCommand, Result<SyncRepositoryOutcome>>
{
    public async ValueTask<Result<SyncRepositoryOutcome>> Handle(
        SyncRepositoryCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RepositoryName))
        {
            return Result.Failure<SyncRepositoryOutcome>(new DomainError(
                "software_knowledge.invalid_repository_name",
                "RepositoryName is required."));
        }

        var spec = configProvider.GetByName(command.RepositoryName.Trim());
        if (spec is null)
        {
            return Result.Failure<SyncRepositoryOutcome>(new DomainError(
                "software_knowledge.repository_not_found",
                $"Repository '{command.RepositoryName}' is not configured."));
        }

        var remoteUrl = RemoteUrl.Parse(spec.RemoteUrl);
        var branch = BranchName.Parse(spec.Branch);
        var acl = AccessControlList.Create(spec.AllowedPrincipals.Select(Principal.Parse));
        var now = DateTimeOffset.UtcNow;
        var correlationId = string.IsNullOrWhiteSpace(command.CorrelationId)
            ? Guid.NewGuid().ToString("N")
            : command.CorrelationId;

        var repository = await repositoryStore.GetByNameAsync(spec.Name, cancellationToken);
        var isNewRepository = repository is null;
        var isInitialSync = repository?.LastSyncedCommitSha is null;
        if (repository is null)
        {
            repository = Repository.Create(RepoId.New(), spec.Name, remoteUrl, branch, acl, now);
            repositoryStore.Add(repository);
        }
        else
        {
            repository.UpdateRemoteAndBranch(remoteUrl, branch, now);
        }

        var gitResult = await gitSyncService.SyncRepositoryAsync(
            spec,
            repository.Id.Value,
            repository.LastSyncedCommitSha?.Value,
            cancellationToken);

        var commitSha = CommitSha.Parse(gitResult.CommitSha);
        var changeKind = repository.RecordSync(commitSha, acl, now);

        if (changeKind == RepositorySyncChange.None)
        {
            return Result.Success(new SyncRepositoryOutcome(
                repository.Id.Value,
                repository.Name,
                commitSha.Value,
                RepositorySyncChange.None,
                0,
                0,
                gitResult.SkippedCount));
        }

        var sortedPrincipals = acl.AllowedPrincipals
            .Select(p => p.ToString())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        if (changeKind == RepositorySyncChange.AclOnly)
        {
            await codeUnitRepository.UpdateRepositoryAclAsync(repository.Id, acl, now, cancellationToken);
            var existingUnits = await codeUnitRepository.ListByRepositoryAsync(repository.Id, cancellationToken);
            var existingUnitIds = existingUnits.Select(u => u.Id.Value).ToArray();

            outbox.Enqueue(new RepositoryAclChangedV1(
                Guid.NewGuid(),
                now,
                command.ActorPrincipal,
                correlationId,
                repository.Id.Value,
                repository.Name,
                repository.AclFingerprint.Value,
                sortedPrincipals,
                existingUnitIds,
                repository.AclVersion));

            await SyncContractsAsync(repository, commitSha, sortedPrincipals, [], command.ActorPrincipal, correlationId, cancellationToken);
            await RebuildGraphSliceAsync(repository, commitSha, sortedPrincipals, [], cancellationToken);

            return Result.Success(new SyncRepositoryOutcome(
                repository.Id.Value,
                repository.Name,
                commitSha.Value,
                RepositorySyncChange.AclOnly,
                0,
                0,
                gitResult.SkippedCount));
        }

        if (isNewRepository)
            await unitOfWork.SaveChangesAsync(cancellationToken);

        var aclAlsoChanged = repository.DomainEvents.Any(e => e is RepositoryAclChanged);
        if (aclAlsoChanged && !isNewRepository)
        {
            await codeUnitRepository.UpdateRepositoryAclAsync(repository.Id, acl, now, cancellationToken);
            var existingUnits = await codeUnitRepository.ListByRepositoryAsync(repository.Id, cancellationToken);
            if (existingUnits.Count > 0)
            {
                outbox.Enqueue(new RepositoryAclChangedV1(
                    Guid.NewGuid(),
                    now,
                    command.ActorPrincipal,
                    correlationId,
                    repository.Id.Value,
                    repository.Name,
                    repository.AclFingerprint.Value,
                    sortedPrincipals,
                    existingUnits.Select(u => u.Id.Value).ToArray(),
                    repository.AclVersion));
            }
        }

        var indexedCount = 0;
        var removedCount = 0;

        foreach (var file in gitResult.ChangedFiles)
        {
            var relPath = RelativePath.Parse(file.RelativePath);

            if (file.ChangeKind == GitSyncFileChangeKind.Deleted)
            {
                var existing = await codeUnitRepository.GetByPathAsync(repository.Id, relPath, cancellationToken);
                if (existing is not null)
                {
                    existing.MarkRemoved(now);
                    codeUnitRepository.Remove(existing);
                    outbox.Enqueue(new CodeUnitRemovedV1(
                        Guid.NewGuid(),
                        now,
                        command.ActorPrincipal,
                        correlationId,
                        existing.Id.Value,
                        repository.Id.Value,
                        repository.Name,
                        relPath.Value));
                    removedCount++;
                }

                continue;
            }

            if (file.ContentBytes is null || string.IsNullOrWhiteSpace(file.FileHash))
                continue;

            var language = string.IsNullOrWhiteSpace(file.Language) ? "text" : file.Language;
            var storageKey = await snapshotStore.SaveSnapshotAsync(
                repository.Id.Value,
                commitSha.Value,
                relPath.Value,
                file.FileHash,
                file.ContentBytes,
                cancellationToken);

            await snapshotCatalog.UpsertSnapshotAsync(
                repository.Id.Value,
                commitSha.Value,
                relPath.Value,
                file.FileHash,
                storageKey,
                language,
                file.LineCount,
                cancellationToken);

            IReadOnlyList<SymbolDescriptor> symbols = [];
            var hasParseErrors = false;
            var contentText = Encoding.UTF8.GetString(file.ContentBytes);
            var parser = parserRegistry.Resolve(language);
            if (parser is not null)
            {
                var parseResult = await parser.ParseDetailedAsync(relPath.Value, language, contentText, cancellationToken);
                symbols = parseResult.Symbols;
                hasParseErrors = parseResult.HasErrors;
            }

            var unit = await codeUnitRepository.GetByPathAsync(repository.Id, relPath, cancellationToken);
            if (unit is null)
            {
                unit = CodeUnit.Create(
                    CodeUnitId.New(),
                    repository.Id,
                    relPath,
                    language,
                    file.FileHash,
                    commitSha,
                    file.LineCount,
                    acl,
                    symbols,
                    now,
                    hasParseErrors);
                codeUnitRepository.Add(unit);
            }
            else
            {
                unit.Update(
                    language,
                    file.FileHash,
                    commitSha,
                    file.LineCount,
                    acl,
                    symbols,
                    now,
                    hasParseErrors);
            }

            var (targetTokens, maxTokens, overlapTokens) = ResolveCodeChunkBudget(indexProfileProvider);
            var chunks = CodeChunker.Chunk(
                repository.Name,
                relPath.Value,
                contentText,
                symbols,
                targetTokens,
                maxTokens,
                overlapTokens);

            outbox.Enqueue(new CodeUnitIndexedV1(
                Guid.NewGuid(),
                now,
                command.ActorPrincipal,
                correlationId,
                unit.Id.Value,
                repository.Id.Value,
                repository.Name,
                relPath.Value,
                commitSha.Value,
                language,
                sortedPrincipals,
                repository.AclVersion,
                chunks));
            indexedCount++;
        }

        await SyncContractsAsync(repository, commitSha, sortedPrincipals, gitResult.ChangedFiles, command.ActorPrincipal, correlationId, cancellationToken);
        await RebuildGraphSliceAsync(repository, commitSha, sortedPrincipals, gitResult.ChangedFiles, cancellationToken);

        return Result.Success(new SyncRepositoryOutcome(
            repository.Id.Value,
            repository.Name,
            commitSha.Value,
            RepositorySyncChange.CommitSynced,
            indexedCount,
            removedCount,
            gitResult.SkippedCount,
            isInitialSync));
    }

    private static (int TargetTokens, int MaxTokens, int OverlapTokens) ResolveCodeChunkBudget(
        IIndexProfileProvider? provider)
    {
        if (provider is null)
            return (300, 512, 40);

        try
        {
            var profile = provider.Get("code");
            return (profile.TargetTokens, profile.MaxTokens, profile.OverlapTokens);
        }
        catch (KeyNotFoundException)
        {
            return (300, 512, 40);
        }
    }

    private async Task SyncContractsAsync(
        Repository repository,
        CommitSha commitSha,
        IReadOnlyList<string> sortedPrincipals,
        IReadOnlyList<GitSyncedFile> changedFiles,
        string actorPrincipal,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (sender is null)
            return;

        await sender.Send(
            new SyncRepositoryContractsCommand(
                repository.Id.Value,
                repository.Name,
                commitSha.Value,
                sortedPrincipals,
                repository.AclVersion,
                changedFiles,
                actorPrincipal,
                correlationId),
            cancellationToken);
    }

    private async Task RebuildGraphSliceAsync(
        Repository repository,
        CommitSha commitSha,
        IReadOnlyList<string> sortedPrincipals,
        IReadOnlyList<GitSyncedFile> changedFiles,
        CancellationToken cancellationToken)
    {
        if (sender is null)
            return;

        await sender.Send(
            new RebuildRepositoryGraphSliceCommand(
                repository.Id.Value,
                repository.Name,
                commitSha.Value,
                sortedPrincipals,
                repository.AclVersion,
                changedFiles),
            cancellationToken);
    }
}
