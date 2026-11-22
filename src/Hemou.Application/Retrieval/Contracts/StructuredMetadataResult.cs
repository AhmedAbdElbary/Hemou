namespace Hemou.Application.Retrieval.Contracts;

public sealed record StructuredMetadataResult(
    IReadOnlyList<StructuredMetadataRowDto> Rows,
    bool IsRejected = false,
    string? RejectionReason = null);
