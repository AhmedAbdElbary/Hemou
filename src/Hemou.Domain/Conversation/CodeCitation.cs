namespace Hemou.Domain.Conversation;

public sealed record CodeCitation(
    string RepositoryName,
    string RelativePath,
    string CommitSha,
    int StartLine,
    int EndLine,
    string? SymbolName,
    string Citation);
