using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Identity;

public sealed class ComplianceOptions
{
    public const string SectionName = "Hemou:Compliance";

    public bool AccessReviewExportEnabled { get; set; } = true;

    [Required(AllowEmptyStrings = false)]
    public string RetentionPolicyVersion { get; set; } = "1.0";
}
