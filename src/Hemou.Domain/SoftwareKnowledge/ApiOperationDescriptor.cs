namespace Hemou.Domain.SoftwareKnowledge;

public sealed record ApiOperationDescriptor
{
    public ApiOperationDescriptor(
        ApiOperationKind kind,
        string identifier,
        string? methodOrDirection,
        string? pathOrTopic,
        string? summary,
        string? requestSchemaJson,
        string? responseSchemaJson,
        EffectiveAuthRequirement effectiveAuth)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("Operation identifier cannot be empty.", nameof(identifier));

        ArgumentNullException.ThrowIfNull(effectiveAuth);

        Kind = kind;
        Identifier = identifier.Trim();
        MethodOrDirection = methodOrDirection;
        PathOrTopic = pathOrTopic;
        Summary = summary;
        RequestSchemaJson = requestSchemaJson;
        ResponseSchemaJson = responseSchemaJson;
        EffectiveAuth = effectiveAuth;
    }

    public ApiOperationKind Kind { get; }
    public string Identifier { get; }
    public string? MethodOrDirection { get; }
    public string? PathOrTopic { get; }
    public string? Summary { get; }
    public string? RequestSchemaJson { get; }
    public string? ResponseSchemaJson { get; }
    public EffectiveAuthRequirement EffectiveAuth { get; }
}