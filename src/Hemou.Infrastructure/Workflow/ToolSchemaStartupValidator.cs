using Hemou.Application.Workflow;
using Microsoft.Extensions.Hosting;

namespace Hemou.Infrastructure.Workflow;

public sealed class ToolSchemaStartupValidator(
    IToolRegistry toolRegistry,
    JsonSchemaToolArgumentValidator validator) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var tool in toolRegistry.ListAll())
            validator.ValidateSchema(tool.ParametersSchemaJson);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
