namespace Hemou.Application.Workflow.Contracts;

public sealed record ToolDescriptorDto(
    string Name,
    string Description,
    string ParametersSchemaJson,
    bool IsWrite = false);
