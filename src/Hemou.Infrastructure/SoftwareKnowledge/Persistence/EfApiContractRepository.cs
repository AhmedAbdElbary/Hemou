using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class EfApiContractRepository : IApiContractRepository, IDisposable
{
    private readonly HemouWriteDbContext _dbContext;
    private readonly List<(ApiContract Aggregate, ApiContractEntity Entity)> _tracked = [];

    public EfApiContractRepository(HemouWriteDbContext dbContext)
    {
        _dbContext = dbContext;
        _dbContext.SavingChanges += OnSavingChanges;
    }

    public async Task<ApiContract?> GetByPathAsync(
        RepoId repositoryId,
        RelativePath relativePath,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Set<ApiContractEntity>()
            .Include(x => x.Operations)
            .FirstOrDefaultAsync(
                x => x.RepositoryId == repositoryId.Value && x.RelativePath == relativePath.Value,
                cancellationToken);

        return entity is null ? null : TrackAndMap(entity);
    }

    public async Task<IReadOnlyList<ApiContract>> ListByRepositoryAsync(
        RepoId repositoryId,
        CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.Set<ApiContractEntity>()
            .Include(x => x.Operations)
            .Where(x => x.RepositoryId == repositoryId.Value)
            .ToListAsync(cancellationToken);

        return entities.Select(TrackAndMap).ToArray();
    }

    public void Add(ApiContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var entity = new ApiContractEntity
        {
            Id = contract.Id.Value,
            RepositoryId = contract.RepositoryId?.Value,
            SourceName = contract.SourceName,
            RelativePath = contract.RelativePath.Value
        };
        CopyToEntity(contract, entity);
        _dbContext.Set<ApiContractEntity>().Add(entity);
        _tracked.Add((contract, entity));
    }

    public void Remove(ApiContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var trackedIndex = _tracked.FindIndex(x => x.Aggregate.Id == contract.Id);
        if (trackedIndex >= 0)
        {
            var entity = _tracked[trackedIndex].Entity;
            _tracked.RemoveAt(trackedIndex);
            _dbContext.Set<ApiContractEntity>().Remove(entity);
            return;
        }

        var stub = new ApiContractEntity { Id = contract.Id.Value, AclVersion = contract.AclVersion };
        _dbContext.Set<ApiContractEntity>().Attach(stub);
        _dbContext.Set<ApiContractEntity>().Remove(stub);
    }

    public void Dispose()
    {
        _dbContext.SavingChanges -= OnSavingChanges;
    }

    private ApiContract TrackAndMap(ApiContractEntity entity)
    {
        var existing = _tracked.FirstOrDefault(x => x.Entity.Id == entity.Id);
        if (existing.Aggregate is not null)
            return existing.Aggregate;

        var operations = entity.Operations
            .OrderBy(o => o.Identifier, StringComparer.Ordinal)
            .Select(o => new ApiOperationDescriptor(
                Enum.Parse<ApiOperationKind>(o.OperationKind),
                o.Identifier,
                o.MethodOrDirection,
                o.PathOrTopic,
                o.Summary,
                o.RequestSchemaJson,
                o.ResponseSchemaJson,
                ApiContractJsonSerializer.DeserializeAuth(o.EffectiveAuthRequirementsJson)))
            .ToArray();

        var definition = new ApiContractDefinition(
            Enum.Parse<ContractKind>(entity.ContractKind),
            new ContractVersion(entity.SpecVersion, entity.Version),
            entity.Title,
            ApiContractJsonSerializer.DeserializeSecuritySchemes(entity.SecuritySchemesJson),
            operations);

        var aggregate = ApiContract.Rehydrate(
            ApiContractId.From(entity.Id),
            entity.RepositoryId is { } repositoryId ? RepoId.From(repositoryId) : null,
            entity.SourceName,
            RelativePath.Parse(entity.RelativePath),
            entity.CommitSha is null ? null : CommitSha.Parse(entity.CommitSha),
            entity.FileHash,
            DependencyFingerprint.Parse(entity.DependencyFingerprint),
            definition,
            AccessControlList.Create(entity.AllowedPrincipals.Select(Principal.Parse)),
            entity.AclVersion,
            entity.UpdatedAt);

        _tracked.Add((aggregate, entity));
        return aggregate;
    }

    private void OnSavingChanges(object? sender, SavingChangesEventArgs e)
    {
        var changed = false;
        foreach (var (aggregate, entity) in _tracked)
        {
            if (CopyToEntity(aggregate, entity))
                changed = true;
        }

        if (changed)
            _dbContext.ChangeTracker.DetectChanges();
    }

    private static bool CopyToEntity(ApiContract aggregate, ApiContractEntity entity)
    {
        var principals = aggregate.AccessControlList.AllowedPrincipals
            .Select(p => p.ToString())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        entity.ContractKind = aggregate.Kind.ToString();
        entity.SpecVersion = aggregate.Version.SpecVersion;
        entity.Version = aggregate.Version.DocumentVersion;
        entity.Title = aggregate.Title;
        entity.CommitSha = aggregate.CommitSha?.Value;
        entity.FileHash = aggregate.FileHash;
        entity.DependencyFingerprint = aggregate.DependencyFingerprint.Value;
        var schemesJson = ApiContractJsonSerializer.SerializeSecuritySchemes(aggregate.SecuritySchemes);
        if (!string.Equals(
                ApiContractJsonSerializer.SerializeSecuritySchemes(
                    ApiContractJsonSerializer.DeserializeSecuritySchemes(entity.SecuritySchemesJson)),
                schemesJson,
                StringComparison.Ordinal))
        {
            entity.SecuritySchemesJson = schemesJson;
        }

        if (!entity.AllowedPrincipals.SequenceEqual(principals, StringComparer.Ordinal))
            entity.AllowedPrincipals = principals;
        entity.AclVersion = aggregate.AclVersion;
        entity.UpdatedAt = aggregate.UpdatedAtUtc;

        if (OperationsMatch(aggregate.Operations, entity.Operations, principals))
            return false;

        entity.Operations.Clear();
        foreach (var operation in aggregate.Operations)
        {
            entity.Operations.Add(new ApiOperationEntity
            {
                Id = Guid.NewGuid(),
                ApiContractId = aggregate.Id.Value,
                OperationKind = operation.Kind.ToString(),
                Identifier = operation.Identifier,
                MethodOrDirection = operation.MethodOrDirection,
                PathOrTopic = operation.PathOrTopic,
                Summary = operation.Summary,
                RequestSchemaJson = operation.RequestSchemaJson,
                ResponseSchemaJson = operation.ResponseSchemaJson,
                EffectiveAuthRequirementsJson = ApiContractJsonSerializer.SerializeAuth(operation.EffectiveAuth),
                AllowedPrincipals = principals
            });
        }

        return true;
    }

    private static bool OperationsMatch(
        IReadOnlyList<ApiOperationDescriptor> expected,
        List<ApiOperationEntity> actual,
        string[] principals)
    {
        if (expected.Count != actual.Count)
            return false;

        var byIdentifier = actual.ToDictionary(a => a.Identifier, StringComparer.Ordinal);
        foreach (var e in expected)
        {
            if (!byIdentifier.TryGetValue(e.Identifier, out var a) ||
                !string.Equals(a.OperationKind, e.Kind.ToString(), StringComparison.Ordinal) ||
                !string.Equals(a.MethodOrDirection, e.MethodOrDirection, StringComparison.Ordinal) ||
                !string.Equals(a.PathOrTopic, e.PathOrTopic, StringComparison.Ordinal) ||
                !string.Equals(a.Summary, e.Summary, StringComparison.Ordinal) ||
                !string.Equals(a.RequestSchemaJson, e.RequestSchemaJson, StringComparison.Ordinal) ||
                !string.Equals(a.ResponseSchemaJson, e.ResponseSchemaJson, StringComparison.Ordinal) ||
                !string.Equals(
                    ApiContractJsonSerializer.SerializeAuth(ApiContractJsonSerializer.DeserializeAuth(a.EffectiveAuthRequirementsJson)),
                    ApiContractJsonSerializer.SerializeAuth(e.EffectiveAuth),
                    StringComparison.Ordinal) ||
                !a.AllowedPrincipals.SequenceEqual(principals, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
