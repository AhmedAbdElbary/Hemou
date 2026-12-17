namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class CodeSymbolEntity
{
    public Guid Id { get; set; }
    public Guid CodeUnitId { get; set; }
    public Guid RepositoryId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string FullyQualifiedName { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public string? DocComment { get; set; }
    public int StartLine { get; set; }
    public int EndLine { get; set; }
    public string[] AllowedPrincipals { get; set; } = [];
    public CodeUnitEntity? CodeUnit { get; set; }
}
