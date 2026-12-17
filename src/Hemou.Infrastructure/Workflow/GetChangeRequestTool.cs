using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class GetChangeRequestTool(MockInternalApiClient client) : IReadToolExecutor
{
    public string ToolName => "get_change_request";

    public async Task<Result<string>> ExecuteAsync(
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var id = doc.RootElement.GetProperty("id").GetString()!;
        var encodedId = Uri.EscapeDataString(id.Trim());
        return await client.GetAsync($"/change-requests/{encodedId}", resolvedBearerToken, cancellationToken);
    }
}
