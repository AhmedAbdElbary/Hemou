using System.Text.Json.Nodes;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>An AsyncAPI operation normalized across 2.x and 3.x; <see cref="Sends"/> is the application's view.</summary>
public sealed record AsyncApiGraphOperation(
    string OperationToken,
    string Address,
    bool Sends,
    JsonNode? Channel,
    IReadOnlyList<AsyncApiGraphMessage> Messages);