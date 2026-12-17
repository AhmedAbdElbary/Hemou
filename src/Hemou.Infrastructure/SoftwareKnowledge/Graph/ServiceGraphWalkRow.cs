namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

internal sealed class ServiceGraphWalkRow
{
    public Guid EdgeId { get; init; }

    public Guid NodeId { get; init; }

    public int Hop { get; init; }
}
