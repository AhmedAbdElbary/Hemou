namespace Hemou.Core.Retrieval;

public sealed record ChatStreamEvent(
    string Type,
    string? Content = null,
    string? ModelId = null);