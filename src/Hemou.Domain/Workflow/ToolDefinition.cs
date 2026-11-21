namespace Hemou.Domain.Workflow;

public sealed record ToolDefinition
{
    public ToolDefinition(
        string name,
        string description,
        string parametersSchemaJson,
        ToolClassification classification,
        IReadOnlyCollection<string> requiredScopes)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Tool name cannot be empty.", nameof(name));
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Tool description cannot be empty.", nameof(description));
        if (string.IsNullOrWhiteSpace(parametersSchemaJson))
            throw new ArgumentException("Tool parameters schema cannot be empty.", nameof(parametersSchemaJson));

        Name = name.Trim();
        Description = description.Trim();
        ParametersSchemaJson = parametersSchemaJson;
        Classification = classification;
        RequiredScopes = requiredScopes
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public string Name { get; }
    public string Description { get; }
    public string ParametersSchemaJson { get; }
    public ToolClassification Classification { get; }
    public IReadOnlyList<string> RequiredScopes { get; }
}
