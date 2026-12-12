namespace Hemou.Application.Admin;

public sealed record AdminDocumentTypeDto(
    string Name,
    string Description,
    IReadOnlyList<AdminClassifierRuleDto> ClassifierRules,
    IReadOnlyList<AdminFieldSchemaDto> Fields);
