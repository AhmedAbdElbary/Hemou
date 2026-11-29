using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed class CodeUnit : AggregateRoot<CodeUnitId>
{
    private readonly List<SymbolDescriptor> _symbols = [];

    private CodeUnit(
        CodeUnitId id,
        RepoId repositoryId,
        RelativePath relativePath,
        string language,
        string fileHash,
        CommitSha commitSha,
        int lineCount,
        AccessControlList accessControlList,
        IEnumerable<SymbolDescriptor> symbols,
        DateTimeOffset updatedAtUtc,
        bool hasParseErrors)
        : base(id)
    {
        RepositoryId = repositoryId;
        RelativePath = relativePath;
        Language = language;
        FileHash = fileHash;
        CommitSha = commitSha;
        LineCount = lineCount;
        HasParseErrors = hasParseErrors;
        AccessControlList = accessControlList;
        _symbols.AddRange(symbols);
        UpdatedAtUtc = updatedAtUtc;
    }

    public RepoId RepositoryId { get; }
    public RelativePath RelativePath { get; }
    public string Language { get; private set; }
    public string FileHash { get; private set; }
    public CommitSha CommitSha { get; private set; }
    public int LineCount { get; private set; }
    public bool HasParseErrors { get; private set; }
    public AccessControlList AccessControlList { get; private set; }
    public IReadOnlyList<SymbolDescriptor> Symbols => _symbols.AsReadOnly();
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static CodeUnit Create(
        CodeUnitId id,
        RepoId repositoryId,
        RelativePath relativePath,
        string language,
        string fileHash,
        CommitSha commitSha,
        int lineCount,
        AccessControlList accessControlList,
        IEnumerable<SymbolDescriptor> symbols,
        DateTimeOffset utcNow,
        bool hasParseErrors = false)
    {
        ValidateUnitFields(language, fileHash, lineCount, accessControlList, symbols);

        var unit = new CodeUnit(
            id,
            repositoryId,
            relativePath,
            language.Trim().ToLowerInvariant(),
            fileHash.Trim().ToLowerInvariant(),
            commitSha,
            lineCount,
            accessControlList,
            symbols,
            utcNow,
            hasParseErrors);

        unit.RaiseDomainEvent(new CodeUnitIndexed(
            unit.Id.Value,
            unit.RepositoryId.Value,
            unit.RelativePath.Value,
            unit.CommitSha.Value,
            utcNow));

        return unit;
    }

    public static CodeUnit Rehydrate(
        CodeUnitId id,
        RepoId repositoryId,
        RelativePath relativePath,
        string language,
        string fileHash,
        CommitSha commitSha,
        int lineCount,
        AccessControlList accessControlList,
        IEnumerable<SymbolDescriptor> symbols,
        DateTimeOffset updatedAtUtc,
        bool hasParseErrors = false)
    {
        ValidateUnitFields(language, fileHash, lineCount, accessControlList, symbols);

        return new CodeUnit(
            id,
            repositoryId,
            relativePath,
            language.Trim().ToLowerInvariant(),
            fileHash.Trim().ToLowerInvariant(),
            commitSha,
            lineCount,
            accessControlList,
            symbols,
            updatedAtUtc,
            hasParseErrors);
    }

    public void Update(
        string language,
        string fileHash,
        CommitSha commitSha,
        int lineCount,
        AccessControlList accessControlList,
        IEnumerable<SymbolDescriptor> symbols,
        DateTimeOffset utcNow,
        bool hasParseErrors = false)
    {
        ArgumentNullException.ThrowIfNull(commitSha);
        ValidateUnitFields(language, fileHash, lineCount, accessControlList, symbols);

        Language = language.Trim().ToLowerInvariant();
        FileHash = fileHash.Trim().ToLowerInvariant();
        CommitSha = commitSha;
        LineCount = lineCount;
        HasParseErrors = hasParseErrors;
        AccessControlList = accessControlList;
        _symbols.Clear();
        _symbols.AddRange(symbols);
        UpdatedAtUtc = utcNow;

        RaiseDomainEvent(new CodeUnitIndexed(
            Id.Value,
            RepositoryId.Value,
            RelativePath.Value,
            CommitSha.Value,
            utcNow));
    }

    public void ApplyAcl(AccessControlList repositoryAcl, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(repositoryAcl);
        AccessControlList = repositoryAcl;
        UpdatedAtUtc = utcNow;
    }

    public void MarkRemoved(DateTimeOffset utcNow)
    {
        RaiseDomainEvent(new CodeUnitRemoved(
            Id.Value,
            RepositoryId.Value,
            RelativePath.Value,
            utcNow));
    }

    private static void ValidateUnitFields(
        string language,
        string fileHash,
        int lineCount,
        AccessControlList accessControlList,
        IEnumerable<SymbolDescriptor> symbols)
    {
        if (string.IsNullOrWhiteSpace(language))
            throw new ArgumentException("Language cannot be empty.", nameof(language));

        if (string.IsNullOrWhiteSpace(fileHash) || fileHash.Trim().Length != 64)
            throw new ArgumentException("FileHash must be a 64-character SHA-256 hex string.", nameof(fileHash));

        if (lineCount < 0)
            throw new ArgumentOutOfRangeException(nameof(lineCount), lineCount, "LineCount cannot be negative.");

        ArgumentNullException.ThrowIfNull(accessControlList);
        ArgumentNullException.ThrowIfNull(symbols);
    }
}
