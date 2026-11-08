namespace Hemou.Infrastructure.Retrieval;

public sealed class EmbeddingDimensionMismatchException(string profileName, int expectedDimensions, int actualDimensions)
    : InvalidOperationException(
        $"Embedding dimension mismatch for profile '{profileName}': expected {expectedDimensions}, actual {actualDimensions}.")
{
    public string ProfileName { get; } = profileName;
    public int ExpectedDimensions { get; } = expectedDimensions;
    public int ActualDimensions { get; } = actualDimensions;
}
