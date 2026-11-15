using Hemou.Infrastructure.Ai;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class IndexProfileOptionsValidator(IOptions<AiProviderOptions> aiOptions)
    : IValidateOptions<IndexProfileOptions>
{
    public ValidateOptionsResult Validate(string? name, IndexProfileOptions options)
    {
        if (options.Count == 0 || !options.ContainsKey("docs"))
            return ValidateOptionsResult.Fail($"{IndexProfileOptions.SectionName}:docs profile is required.");

        var ai = aiOptions.Value;

        foreach (var (profileName, item) in options)
        {
            if (string.IsNullOrWhiteSpace(item.EmbeddingModel))
                return ValidateOptionsResult.Fail($"Index profile '{profileName}' requires EmbeddingModel.");

            if (item.EmbeddingDimensions <= 0)
                return ValidateOptionsResult.Fail($"Index profile '{profileName}' requires EmbeddingDimensions > 0.");

            if (string.IsNullOrWhiteSpace(item.FullTextConfig))
                return ValidateOptionsResult.Fail($"Index profile '{profileName}' requires FullTextConfig.");

            if (item.Chunking.OverlapTokens < 0 ||
                item.Chunking.TargetTokens <= item.Chunking.OverlapTokens ||
                item.Chunking.MaxTokens < item.Chunking.TargetTokens)
            {
                return ValidateOptionsResult.Fail(
                    $"Index profile '{profileName}' has invalid chunking budget (require 0 <= Overlap < Target <= Max).");
            }

            if (item.Retrieval.VectorWeight < 0 || item.Retrieval.FtsWeight < 0)
            {
                return ValidateOptionsResult.Fail(
                    $"Index profile '{profileName}' retrieval weights cannot be negative.");
            }

            if (item.Retrieval.VectorWeight == 0 && item.Retrieval.FtsWeight == 0)
            {
                return ValidateOptionsResult.Fail(
                    $"Index profile '{profileName}' retrieval VectorWeight and FtsWeight cannot both be zero.");
            }

            if (!string.Equals(item.EmbeddingModel, ai.EmbeddingModel, StringComparison.Ordinal) ||
                item.EmbeddingDimensions != ai.EmbeddingDimensions)
            {
                return ValidateOptionsResult.Fail(
                    $"Index profile '{profileName}' ({item.EmbeddingModel}, {item.EmbeddingDimensions} dims) does not match {AiProviderOptions.SectionName} ({ai.EmbeddingModel}, {ai.EmbeddingDimensions} dims).");
            }
        }

        return ValidateOptionsResult.Success;
    }
}
