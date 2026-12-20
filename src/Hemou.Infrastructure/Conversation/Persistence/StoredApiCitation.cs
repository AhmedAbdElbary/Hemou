namespace Hemou.Infrastructure.Conversation.Persistence;

internal sealed record StoredApiCitation(
    Guid ContractId,
    string RelativePath,
    string? CommitSha,
    string OperationIdentifier,
    string OperationKind,
    string? MethodOrDirection,
    string? PathOrTopic,
    string Citation);
