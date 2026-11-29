namespace Hemou.Infrastructure.Conversation.Persistence;

internal sealed record StoredCodeCitation(
    string RepositoryName,
    string RelativePath,
    string CommitSha,
    int StartLine,
    int EndLine,
    string? SymbolName,
    string Citation);
