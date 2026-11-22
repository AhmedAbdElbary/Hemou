using Hemou.SharedKernel;

namespace Hemou.Application.Workflow;

public interface IToolArgumentValidator
{
    Result Validate(string schemaJson, string argumentsJson);
}
