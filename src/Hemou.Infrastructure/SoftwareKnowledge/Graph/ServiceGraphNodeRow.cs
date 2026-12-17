namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

internal sealed class ServiceGraphNodeRow
{
    public Guid Id { get; init; }

    public string CanonicalKey { get; init; } = string.Empty;

    public string Kind { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public string Provenance { get; init; } = string.Empty;

    public double Confidence { get; init; }
}
