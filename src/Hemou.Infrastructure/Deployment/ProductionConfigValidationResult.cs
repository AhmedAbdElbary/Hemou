namespace Hemou.Infrastructure.Deployment;

public sealed record ProductionConfigValidationResult(IReadOnlyList<string> Violations)
{
    public bool IsValid => Violations.Count == 0;
}
