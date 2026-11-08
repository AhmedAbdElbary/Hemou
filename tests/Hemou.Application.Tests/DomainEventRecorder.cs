using Hemou.SharedKernel;

namespace Hemou.Application.Tests;

public sealed class DomainEventRecorder
{
    public List<(IDomainEvent Event, int SaveChangesCountAtDispatch)> Received { get; } = [];
}
