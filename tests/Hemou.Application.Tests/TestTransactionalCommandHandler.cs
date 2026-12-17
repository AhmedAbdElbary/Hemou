using Mediator;

namespace Hemou.Application.Tests;

public sealed class TestTransactionalCommandHandler(FakeUnitOfWork unitOfWork)
    : ICommandHandler<TestTransactionalCommand, string>
{
    public ValueTask<string> Handle(TestTransactionalCommand command, CancellationToken cancellationToken)
    {
        unitOfWork.EnqueueEvent(new TestDomainEvent(command.Payload, DateTimeOffset.UtcNow));

        if (command.ThrowInHandler)
            throw new InvalidOperationException("Simulated handler failure.");

        return ValueTask.FromResult(command.Payload);
    }
}
