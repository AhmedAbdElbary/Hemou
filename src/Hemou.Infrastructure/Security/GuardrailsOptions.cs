using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Security;

public sealed class GuardrailsOptions
{
    public const string SectionName = "Hemou:Guardrails";

    public bool Enabled { get; init; } = true;
    public bool BlockDirectInjection { get; init; } = true;

    [Range(0.1, 1.0)]
    public double MaxIndirectRiskScore { get; init; } = 0.7;
}
