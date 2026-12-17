using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class EfCodeUnitRepository : ICodeUnitRepository, IDisposable
{
    private readonly HemouWriteDbContext _dbContext;
    private readonly IDbSession _dbSession;
    private readonly List<(CodeUnit Aggregate, CodeUnitEntity Entity)> _tracked = [];

    public EfCodeUnitRepository(HemouWriteDbContext dbContext, IDbSession dbSession)
    {
        _dbContext = dbContext;
        _dbSession = dbSession;
        _dbContext.SavingChanges += OnSavingChanges;
    }

    public async Task<CodeUnit?> GetAsync(CodeUnitId id, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Set<CodeUnitEntity>()
            .Include(x => x.Symbols)
            .FirstOrDefaultAsync(x => x.Id == id.Value, cancellationToken);

        return entity is null ? null : TrackAndMap(entity);
    }

    public async Task<CodeUnit?> GetByPathAsync(
        RepoId repositoryId,
        RelativePath relativePath,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Set<CodeUnitEntity>()
            .Include(x => x.Symbols)
            .FirstOrDefaultAsync(
                x => x.RepositoryId == repositoryId.Value && x.RelativePath == relativePath.Value,
                cancellationToken);

        return entity is null ? null : TrackAndMap(entity);
    }

    public async Task<IReadOnlyList<CodeUnit>> ListByRepositoryAsync(
        RepoId repositoryId,
        CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.Set<CodeUnitEntity>()
            .Include(x => x.Symbols)
            .Where(x => x.RepositoryId == repositoryId.Value)
            .ToListAsync(cancellationToken);

        return entities.Select(TrackAndMap).ToArray();
    }

    public async Task UpdateRepositoryAclAsync(
        RepoId repositoryId,
        AccessControlList acl,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(acl);

        var principals = acl.AllowedPrincipals
            .Select(p => p.ToString())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        foreach (var (aggregate, _) in _tracked.Where(t => t.Aggregate.RepositoryId == repositoryId))
            aggregate.ApplyAcl(acl, utcNow);

        if (_dbSession.Connection is null || _dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to update repository ACLs.");

        await using var cmd = new NpgsqlCommand(
            """
            UPDATE software_knowledge.code_units
            SET allowed_principals = @allowed_principals,
                updated_at = @updated_at
            WHERE repository_id = @repository_id;

            UPDATE software_knowledge.code_symbols
            SET allowed_principals = @allowed_principals
            WHERE repository_id = @repository_id;
            """,
            _dbSession.Connection,
            _dbSession.Transaction);

        cmd.Parameters.AddWithValue("repository_id", repositoryId.Value);
        cmd.Parameters.AddWithValue("updated_at", utcNow);
        cmd.Parameters.Add(new NpgsqlParameter("allowed_principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = principals
        });

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public void Add(CodeUnit codeUnit)
    {
        ArgumentNullException.ThrowIfNull(codeUnit);
        var entity = new CodeUnitEntity
        {
            Id = codeUnit.Id.Value,
            RepositoryId = codeUnit.RepositoryId.Value,
            RelativePath = codeUnit.RelativePath.Value
        };
        CopyToEntity(codeUnit, entity);
        _dbContext.Set<CodeUnitEntity>().Add(entity);
        _tracked.Add((codeUnit, entity));
    }

    public void Remove(CodeUnit codeUnit)
    {
        ArgumentNullException.ThrowIfNull(codeUnit);
        var trackedIndex = _tracked.FindIndex(x => x.Aggregate.Id == codeUnit.Id);
        if (trackedIndex >= 0)
        {
            var entity = _tracked[trackedIndex].Entity;
            _tracked.RemoveAt(trackedIndex);
            _dbContext.Set<CodeUnitEntity>().Remove(entity);
            return;
        }

        var stub = new CodeUnitEntity { Id = codeUnit.Id.Value };
        _dbContext.Set<CodeUnitEntity>().Attach(stub);
        _dbContext.Set<CodeUnitEntity>().Remove(stub);
    }

    public void Dispose()
    {
        _dbContext.SavingChanges -= OnSavingChanges;
    }

    private CodeUnit TrackAndMap(CodeUnitEntity entity)
    {
        var existing = _tracked.FirstOrDefault(x => x.Entity.Id == entity.Id);
        if (existing.Aggregate is not null)
            return existing.Aggregate;

        var acl = AccessControlList.Create(entity.AllowedPrincipals.Select(Principal.Parse));
        var symbols = entity.Symbols
            .Select(s => new SymbolDescriptor(
                Enum.Parse<SymbolKind>(s.Kind, ignoreCase: true),
                s.FullyQualifiedName,
                s.Signature,
                new LineRange(s.StartLine, s.EndLine),
                s.DocComment))
            .ToArray();

        var aggregate = CodeUnit.Rehydrate(
            CodeUnitId.From(entity.Id),
            RepoId.From(entity.RepositoryId),
            RelativePath.Parse(entity.RelativePath),
            entity.Language,
            entity.FileHash,
            CommitSha.Parse(entity.CommitSha),
            entity.LineCount,
            acl,
            symbols,
            entity.UpdatedAt,
            entity.HasParseErrors);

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

    private static bool CopyToEntity(CodeUnit aggregate, CodeUnitEntity entity)
    {
        var principals = aggregate.AccessControlList.AllowedPrincipals
            .Select(p => p.ToString())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        entity.Language = aggregate.Language;
        entity.FileHash = aggregate.FileHash;
        entity.CommitSha = aggregate.CommitSha.Value;
        entity.LineCount = aggregate.LineCount;
        entity.HasParseErrors = aggregate.HasParseErrors;
        entity.AllowedPrincipals = principals;
        entity.UpdatedAt = aggregate.UpdatedAtUtc;

        if (SymbolsMatch(aggregate.Symbols, entity.Symbols, principals))
            return false;

        entity.Symbols.Clear();
        foreach (var sym in aggregate.Symbols)
        {
            entity.Symbols.Add(new CodeSymbolEntity
            {
                Id = Guid.NewGuid(),
                CodeUnitId = aggregate.Id.Value,
                RepositoryId = aggregate.RepositoryId.Value,
                Kind = sym.Kind.ToString(),
                FullyQualifiedName = sym.FullyQualifiedName,
                Signature = sym.Signature,
                DocComment = sym.DocComment,
                StartLine = sym.LineRange.StartLine,
                EndLine = sym.LineRange.EndLine,
                AllowedPrincipals = principals
            });
        }

        return true;
    }

    private static bool SymbolsMatch(
        IReadOnlyList<SymbolDescriptor> expected,
        List<CodeSymbolEntity> actual,
        string[] principals)
    {
        if (expected.Count != actual.Count)
            return false;

        for (var i = 0; i < expected.Count; i++)
        {
            var e = expected[i];
            var a = actual[i];
            if (!string.Equals(a.Kind, e.Kind.ToString(), StringComparison.Ordinal) ||
                !string.Equals(a.FullyQualifiedName, e.FullyQualifiedName, StringComparison.Ordinal) ||
                !string.Equals(a.Signature, e.Signature, StringComparison.Ordinal) ||
                !string.Equals(a.DocComment, e.DocComment, StringComparison.Ordinal) ||
                a.StartLine != e.LineRange.StartLine ||
                a.EndLine != e.LineRange.EndLine ||
                !a.AllowedPrincipals.SequenceEqual(principals, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
