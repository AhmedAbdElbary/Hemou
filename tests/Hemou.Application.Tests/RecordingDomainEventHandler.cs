using Hemou.Application.Common;
using Mediator;

namespace Hemou.Application.Tests;

public sealed class RecordingDomainEventHandler(
    FakeUnitOfWork unitOfWork,
    DomainEventRecorder recorder)
    : INotificationHandler<DomainEventNotification>
{
    public ValueTask Handle(DomainEventNotification notification, CancellationToken cancellationToken)
    {
        recorder.Received.Add((notification.DomainEvent, unitOfWork.SaveChangesCount));
        return ValueTask.CompletedTask;
    }
}
