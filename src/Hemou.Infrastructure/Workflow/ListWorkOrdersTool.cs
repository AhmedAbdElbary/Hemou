using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class ListWorkOrdersTool(MockInternalApiClient client) : IReadToolExecutor
{
    public string ToolName => "list_work_orders";

    public async Task<Result<string>> ExecuteAsync(
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var assetTag = doc.RootElement.GetProperty("assetTag").GetString()!;
        var encodedTag = Uri.EscapeDataString(assetTag.Trim());
        return await client.GetAsync($"/work-orders?assetTag={encodedTag}", resolvedBearerToken, cancellationToken);
    }
}
