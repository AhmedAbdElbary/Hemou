namespace Hemou.Application.Retrieval;

public sealed record RouterBranchSettings(
    int MaxConcurrentBranches,
    int PerProfileCandidateLimit);
