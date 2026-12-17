namespace Hemou.Infrastructure.Ai;

internal sealed record EmbeddingResponseDto(string? Model, List<EmbeddingItemDto>? Data);
