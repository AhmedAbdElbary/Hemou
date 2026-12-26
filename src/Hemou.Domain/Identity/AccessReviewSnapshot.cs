namespace Hemou.Domain.Identity;

public sealed record AccessReviewSnapshot
{
    public AccessReviewSnapshot(
        DateTimeOffset generatedAtUtc,
        string generatedBy,
        string retentionPolicyVersion,
        int roleCount,
        int principalAclGrantCount,
        int observedPrincipalCount)
    {
        if (string.IsNullOrWhiteSpace(generatedBy))
            throw new ArgumentException("GeneratedBy cannot be empty.", nameof(generatedBy));
        if (string.IsNullOrWhiteSpace(retentionPolicyVersion))
            throw new ArgumentException("RetentionPolicyVersion cannot be empty.", nameof(retentionPolicyVersion));

        GeneratedAtUtc = generatedAtUtc;
        GeneratedBy = generatedBy.Trim();
        RetentionPolicyVersion = retentionPolicyVersion.Trim();
        RoleCount = roleCount;
        PrincipalAclGrantCount = principalAclGrantCount;
        ObservedPrincipalCount = observedPrincipalCount;
    }

    public DateTimeOffset GeneratedAtUtc { get; }
    public string GeneratedBy { get; }
    public string RetentionPolicyVersion { get; }
    public int RoleCount { get; }
    public int PrincipalAclGrantCount { get; }
    public int ObservedPrincipalCount { get; }
}
