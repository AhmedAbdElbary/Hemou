namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class ClassifierRuleOptions
{
    public string Kind { get; init; } = "TextContains";

    public string Pattern { get; init; } = string.Empty;

    public double Weight { get; init; } = 1.0;
}
