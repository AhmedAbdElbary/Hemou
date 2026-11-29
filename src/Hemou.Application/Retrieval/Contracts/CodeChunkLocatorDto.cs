namespace Hemou.Application.Retrieval.Contracts;

public sealed record CodeChunkLocatorDto(
    string Repo,
    string Path,
    string CommitSha,
    int StartLine,
    int EndLine,
    string? SymbolName);
