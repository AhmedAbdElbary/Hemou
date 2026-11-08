using Hemou.SharedKernel;

namespace Hemou.Application.Tests;

public sealed record TestDomainEvent(string Payload, DateTimeOffset OccurredAtUtc) : IDomainEvent;
