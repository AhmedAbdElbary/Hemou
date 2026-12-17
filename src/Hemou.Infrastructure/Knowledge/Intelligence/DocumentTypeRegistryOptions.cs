namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class DocumentTypeRegistryOptions
{
    public const string SectionName = "Hemou:DocumentIntelligence";

    public double ConfidenceThreshold { get; init; } = 0.70;

    public DocumentTypeOptions[] Types { get; init; } = [];

    public TitleBlockTemplateOptions[] TitleBlockTemplates { get; init; } = [];
}
