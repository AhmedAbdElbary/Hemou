namespace Hemou.MockInternalApi;

public sealed record ChangeRequestRecord(
    string Id,
    string AssetTag,
    string Title,
    string Status,
    string RequestedBy,
    string Summary,
    DateOnly CreatedDate);
