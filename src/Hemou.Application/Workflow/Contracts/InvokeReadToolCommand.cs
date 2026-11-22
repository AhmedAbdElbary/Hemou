using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record InvokeReadToolCommand(
    string ToolName,
    string ArgumentsJson) : ICommand<Result<ToolInvocationResponseDto>>;
