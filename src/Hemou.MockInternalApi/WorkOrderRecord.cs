namespace Hemou.MockInternalApi;

public sealed record WorkOrderRecord(
    string Id,
    string AssetTag,
    string Title,
    string Priority,
    string Status,
    string AssignedTeam,
    DateOnly DueDate);
