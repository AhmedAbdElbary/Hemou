namespace Hemou.Infrastructure.Ai;

internal sealed record ChatCompletionDto(string? Model, List<ChatChoiceDto>? Choices, UsageDto? Usage);
