using System.Text.Json.Nodes;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

public sealed record AsyncApiGraphMessage(JsonNode? Node, string? FallbackName);