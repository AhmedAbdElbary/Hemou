using System.Text.Json;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiOperationDto(
    Guid Id,
    string Identifier,
    string OperationKind,
    string? MethodOrDirection,
    string? PathOrTopic,
    string? Summary,
    JsonElement? RequestSchema,
    JsonElement? ResponseSchema,
    JsonElement EffectiveAuth);