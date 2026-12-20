using Hemou.SharedKernel;

namespace Hemou.Domain.Identity;

public sealed record DataSubjectDeletionCompleted(
    Guid RequestId,
    string SubjectId,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
