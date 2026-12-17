namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class TitleBlockTemplateOptions
{
    public string Id { get; init; } = string.Empty;

    public string[] SignatureRules { get; init; } = [];

    public TitleBlockZoneOptions[] Zones { get; init; } = [];
}
