namespace Hemou.Application.SoftwareKnowledge.Graph;

/// <summary>
/// Extracts declared and inferred graph facts from repository files. Implementations must tolerate malformed input
/// (skip the file) and only let cancellation escape.
/// </summary>
public interface IServiceGraphExtractor
{
    ValueTask<GraphExtractionResult> ExtractAsync(GraphExtractionContext context, CancellationToken cancellationToken);
}