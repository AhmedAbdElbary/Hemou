using Hemou.Application.Common;
using Mediator;

namespace Hemou.Application.Tests;

public sealed record TestTransactionalCommand(string Payload, bool ThrowInHandler = false)
    : ICommand<string>, ITransactionalCommand;
