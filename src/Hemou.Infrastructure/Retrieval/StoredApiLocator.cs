namespace Hemou.Infrastructure.Retrieval;

internal sealed record StoredApiLocator(
    Guid ContractId,
    string RelativePath,
    string? CommitSha,
    string OperationIdentifier,
    string Kind,
    string? Method,
    string? PathOrTopic);
