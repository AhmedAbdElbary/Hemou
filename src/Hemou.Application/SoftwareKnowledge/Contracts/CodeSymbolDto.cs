namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record CodeSymbolDto(
    Guid Id,
    Guid CodeUnitId,
    string RepositoryName,
    string RelativePath,
    string Kind,
    string FullyQualifiedName,
    string Signature,
    string? DocComment,
    int StartLine,
    int EndLine,
    string CommitSha,
    string Citation);
