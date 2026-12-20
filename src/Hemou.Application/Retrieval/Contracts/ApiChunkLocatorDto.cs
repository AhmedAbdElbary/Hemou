namespace Hemou.Application.Retrieval.Contracts;

public sealed record ApiChunkLocatorDto(
    Guid ContractId,
    string RelativePath,
    string? CommitSha,
    string OperationIdentifier,
    string Kind,
    string? Method,
    string? PathOrTopic);
