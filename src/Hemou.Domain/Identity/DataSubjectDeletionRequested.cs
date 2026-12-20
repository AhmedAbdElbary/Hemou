using Hemou.SharedKernel;

namespace Hemou.Domain.Identity;

public sealed record DataSubjectDeletionRequested(
    Guid RequestId,
    string SubjectId,
    string RequestedBy,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
