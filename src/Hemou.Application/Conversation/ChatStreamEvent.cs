using System.Text.Json.Serialization;

namespace Hemou.Application.Conversation;

public sealed record ChatStreamEvent(
    string Type,
    string? Content = null,
    string? ModelId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CitationEventDto? Citation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConversationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ToolCallEventDto? ToolCall = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ApprovalRequiredEventDto? ApprovalRequired = null);
