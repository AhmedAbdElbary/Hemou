using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.SharedKernel;
using Json.Schema;

namespace Hemou.Infrastructure.Workflow;

public sealed class JsonSchemaToolArgumentValidator : IToolArgumentValidator
{
    public Result Validate(string schemaJson, string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
            return Result.Failure(new DomainError("workflow.invalid_arguments", "Tool arguments JSON cannot be empty."));

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(argumentsJson);
        }
        catch (JsonException)
        {
            return Result.Failure(new DomainError("workflow.invalid_arguments", "Tool arguments must be valid JSON."));
        }

        using (doc)
        {
            var schema = JsonSchema.FromText(schemaJson);
            var evaluation = schema.Evaluate(doc.RootElement, new EvaluationOptions
            {
                OutputFormat = OutputFormat.Flag
            });

            if (!evaluation.IsValid)
            {
                return Result.Failure(new DomainError(
                    "workflow.invalid_arguments",
                    "Tool arguments failed JSON schema validation."));
            }
        }

        return Result.Success();
    }
}
