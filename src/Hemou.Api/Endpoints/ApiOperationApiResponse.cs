using System.Text.Json;

namespace Hemou.Api.Endpoints;

internal sealed record ApiOperationApiResponse(
    Guid Id,
    string Identifier,
    string OperationKind,
    string? MethodOrDirection,
    string? PathOrTopic,
    string? Summary,
    JsonElement? RequestSchema,
    JsonElement? ResponseSchema,
    JsonElement EffectiveAuth);