namespace Hemou.Application.Workflow.Contracts;

public interface IReadToolCatalog
{
    IReadOnlyList<ToolDescriptorDto> ListEnabledReadTools();
}
