using Hemou.SharedKernel;

namespace Hemou.Application.Workflow;

public interface IReadToolExecutor
{
    string ToolName { get; }

    Task<Result<string>> ExecuteAsync(
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default);
}
