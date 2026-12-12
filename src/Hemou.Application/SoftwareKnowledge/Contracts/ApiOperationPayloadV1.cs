namespace Hemou.Application.SoftwareKnowledge.Contracts;

/// <summary>
/// One API operation carried by <see cref="ApiContractIndexedV1"/>; consumers build one retrieval chunk per entry.
/// <see cref="EffectiveAuthJson"/> is <c>{"kind":"unknown"}</c>, <c>{"kind":"anonymous"}</c> or
/// <c>{"kind":"requirements","alternatives":[[{"scheme":"name","scopes":["s"]}]]}</c> (OR of AND-sets; an empty
/// inner array is an anonymous alternative).
/// </summary>
public sealed record ApiOperationPayloadV1(
    string Identifier,
    string OperationKind,
    string? MethodOrDirection,
    string? PathOrTopic,
    string? Summary,
    string? RequestSchemaJson,
    string? ResponseSchemaJson,
    string EffectiveAuthJson);