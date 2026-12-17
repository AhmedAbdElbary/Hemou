namespace Hemou.Infrastructure.SoftwareKnowledge.Git;

public sealed record GitProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);
