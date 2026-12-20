using Hemou.SharedKernel;

namespace Hemou.Domain.Identity;

public sealed record AccessReviewExported(
    string ExportedBy,
    string Format,
    string RetentionPolicyVersion,
    int RoleCount,
    int PrincipalAclGrantCount,
    int ObservedPrincipalCount,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
