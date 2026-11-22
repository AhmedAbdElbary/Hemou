namespace Hemou.Domain.Knowledge.Intelligence;

public sealed record DocumentTypeDefinition(
    string Name,
    IReadOnlyList<ClassifierRule> ClassifierRules,
    IReadOnlyList<FieldSchemaDefinition> FieldSchemas,
    IReadOnlyList<string> TitleBlockTemplateRefs,
    string ChunkingStrategy,
    string DisplayLabel,
    double? ConfidenceThreshold);
