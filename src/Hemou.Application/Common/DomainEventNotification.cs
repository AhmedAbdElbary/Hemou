using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Common;

public sealed record DomainEventNotification(IDomainEvent DomainEvent) : INotification;
