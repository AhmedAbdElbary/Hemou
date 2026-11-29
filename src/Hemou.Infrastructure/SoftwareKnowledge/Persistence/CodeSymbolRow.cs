namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

internal sealed class CodeSymbolRow
{
    public Guid Id { get; init; }
    public Guid CodeUnitId { get; init; }
    public string RepositoryName { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string FullyQualifiedName { get; init; } = string.Empty;
    public string Signature { get; init; } = string.Empty;
    public string? DocComment { get; init; }
    public int StartLine { get; init; }
    public int EndLine { get; init; }
    public string CommitSha { get; init; } = string.Empty;
}
