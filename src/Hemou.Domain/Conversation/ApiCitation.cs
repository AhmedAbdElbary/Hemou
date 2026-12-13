namespace Hemou.Domain.Conversation;

public sealed record ApiCitation(
    Guid ContractId,
    string RelativePath,
    string? CommitSha,
    string OperationIdentifier,
    string OperationKind,
    string? MethodOrDirection,
    string? PathOrTopic,
    string Citation);
