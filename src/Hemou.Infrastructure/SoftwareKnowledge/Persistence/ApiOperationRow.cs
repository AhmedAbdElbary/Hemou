namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

internal sealed class ApiOperationRow
{
    public Guid Id { get; init; }
    public string Identifier { get; init; } = string.Empty;
    public string OperationKind { get; init; } = string.Empty;
    public string? MethodOrDirection { get; init; }
    public string? PathOrTopic { get; init; }
    public string? Summary { get; init; }
    public string? RequestSchemaJson { get; init; }
    public string? ResponseSchemaJson { get; init; }
    public string EffectiveAuthJson { get; init; } = """{"kind":"unknown"}""";
}