namespace Hemou.Application.Retrieval.Contracts;

public interface IStructuredQuestionDetector
{
    StructuredMetadataQuery? TryDetect(
        string question,
        IReadOnlyCollection<string> callerPrincipals,
        string? source = null,
        bool includeSuperseded = false,
        DateOnly? referenceDate = null);
}
