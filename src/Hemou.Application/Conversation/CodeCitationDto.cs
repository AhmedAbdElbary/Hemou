namespace Hemou.Application.Conversation;

public sealed record CodeCitationDto(
    string RepositoryName,
    string RelativePath,
    string CommitSha,
    int StartLine,
    int EndLine,
    string? SymbolName,
    string Citation);
