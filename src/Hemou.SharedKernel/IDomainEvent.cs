namespace Hemou.SharedKernel;

public interface IDomainEvent
{
    DateTimeOffset OccurredAtUtc { get; }
}
