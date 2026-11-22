using Hemou.Application.Workflow.Contracts;

namespace Hemou.Application.Workflow;

public interface IWorkflowToolCatalog
{
    IReadOnlyList<ToolDescriptorDto> ListEnabledTools();
}
