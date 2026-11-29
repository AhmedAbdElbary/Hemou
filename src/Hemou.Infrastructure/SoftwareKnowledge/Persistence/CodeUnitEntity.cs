namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class CodeUnitEntity
{
    public Guid Id { get; set; }
    public Guid RepositoryId { get; set; }
    public string RelativePath { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public string CommitSha { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public bool HasParseErrors { get; set; }
    public string[] AllowedPrincipals { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
    public List<CodeSymbolEntity> Symbols { get; set; } = [];
}
