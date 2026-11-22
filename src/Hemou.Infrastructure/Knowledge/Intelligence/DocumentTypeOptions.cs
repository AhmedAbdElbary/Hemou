namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class DocumentTypeOptions
{
    public string Name { get; init; } = string.Empty;

    public ClassifierRuleOptions[] ClassifierRules { get; init; } = [];

    public FieldSchemaOptions[] FieldSchemas { get; init; } = [];

    public string[] TitleBlockTemplateRefs { get; init; } = [];

    public string ChunkingStrategy { get; init; } = "Generic";

    public string DisplayLabel { get; init; } = string.Empty;

    public double? ConfidenceThreshold { get; init; }
}
