namespace Hemou.MockInternalApi;

public sealed record CreateChangeRequestBody(
    string AssetTag,
    string Title,
    string Summary,
    string? RequestedBy = null);
