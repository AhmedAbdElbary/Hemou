namespace Hemou.Application.Identity.Contracts;

public sealed record ComplianceSettings(
    bool AccessReviewExportEnabled,
    string RetentionPolicyVersion);
