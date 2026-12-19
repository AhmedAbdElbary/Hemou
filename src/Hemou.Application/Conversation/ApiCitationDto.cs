namespace Hemou.Application.Conversation;

public sealed record ApiCitationDto(
    string ContractId,
    string RelativePath,
    string? CommitSha,
    string OperationIdentifier,
    string OperationKind,
    string? MethodOrDirection,
    string? PathOrTopic,
    string Citation);
