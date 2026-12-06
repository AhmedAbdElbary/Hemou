namespace Hemou.Infrastructure.Ai;

internal sealed record ToolCallDto(string? Id, string? Type, FunctionCallDto? Function);
