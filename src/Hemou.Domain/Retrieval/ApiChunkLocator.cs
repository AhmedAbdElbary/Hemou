namespace Hemou.Domain.Retrieval;

public sealed record ApiChunkLocator(
    Guid ContractId,
    string RelativePath,
    string? CommitSha,
    string OperationIdentifier,
    string Kind,
    string? Method,
    string? PathOrTopic);
