using Hemou.Domain.Workflow;

namespace Hemou.Application.Workflow;

public interface IToolRegistry
{
    ToolDefinition? Get(string name);

    IReadOnlyList<ToolDefinition> ListAll();
}
