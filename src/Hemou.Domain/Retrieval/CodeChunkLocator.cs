namespace Hemou.Domain.Retrieval;

public sealed record CodeChunkLocator(
    string Repo = "",
    string Path = "",
    string CommitSha = "",
    int StartLine = 0,
    int EndLine = 0,
    string? SymbolName = null);
