using System.Text;
using Hemou.Application.Common;
using Hemou.Application.SoftwareKnowledge.Contracts;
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
    IUnitOfWork unitOfWork)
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
                existingUnitIds));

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
                    existingUnits.Select(u => u.Id.Value).ToArray()));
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
            var parser = parserRegistry.Resolve(language);
            if (parser is not null)
            {
                var contentText = Encoding.UTF8.GetString(file.ContentBytes);
                symbols = await parser.ParseAsync(relPath.Value, language, contentText, cancellationToken);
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
                    now);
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
                    now);
            }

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
                sortedPrincipals));
            indexedCount++;
        }

        return Result.Success(new SyncRepositoryOutcome(
            repository.Id.Value,
            repository.Name,
            commitSha.Value,
            RepositorySyncChange.CommitSynced,
            indexedCount,
            removedCount,
            gitResult.SkippedCount));
    }
}
