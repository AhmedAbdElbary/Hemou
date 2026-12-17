namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

internal sealed class ServiceGraphEdgeRow
{
    public Guid Id { get; init; }

    public Guid FromNodeId { get; init; }

    public Guid ToNodeId { get; init; }

    public string Kind { get; init; } = string.Empty;

    public string Protocol { get; init; } = string.Empty;

    public string Provenance { get; init; } = string.Empty;

    public double Confidence { get; init; }

    public string Repository { get; init; } = string.Empty;

    public string Path { get; init; } = string.Empty;

    public string CommitSha { get; init; } = string.Empty;

    public int StartLine { get; init; }

    public int EndLine { get; init; }
}
