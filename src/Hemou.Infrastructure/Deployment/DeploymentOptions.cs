namespace Hemou.Infrastructure.Deployment;

public sealed class DeploymentOptions
{
    public const string SectionName = "Hemou:Deployment";

    public DeploymentMode Mode { get; init; } = DeploymentMode.Local;
}
