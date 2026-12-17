namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GraphEvidenceLocatorDto(
    string Repository,
    string Path,
    string CommitSha,
    int StartLine,
    int EndLine);
