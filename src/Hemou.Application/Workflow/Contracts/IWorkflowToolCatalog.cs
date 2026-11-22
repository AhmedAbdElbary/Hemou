namespace Hemou.Application.Workflow.Contracts;

public interface IWorkflowToolCatalog
{
    IReadOnlyList<ToolDescriptorDto> ListEnabledTools();
}
