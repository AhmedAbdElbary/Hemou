using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge.Revisions;

public sealed record RevisionCurrentChanged(
    Guid RevisionGroupId,
    string IdentityKey,
    Guid? PreviousCurrentDocumentId,
    Guid? NewCurrentDocumentId,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
