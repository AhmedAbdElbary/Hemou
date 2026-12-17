namespace Hemou.Application.Admin;

public sealed record AccessReviewReportDto(
    DateTimeOffset GeneratedAtUtc,
    string GeneratedBy,
    string RetentionPolicyVersion,
    AccessReviewRoleMatrixSectionDto RolePermissionMatrix,
    AccessReviewAclGrantsSectionDto PrincipalAclGrants,
    AccessReviewObservedPrincipalsSectionDto ObservedPrincipals);
