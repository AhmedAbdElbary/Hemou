namespace Hemou.Application.Admin;

public sealed record AdminIndexProfileProvidersRequest(
    string? EmbeddingProviderId,
    string? ExtractionProviderId,
    string? OcrProviderId);
