namespace Hemou.Application.Evaluation.Contracts;

public interface IEvalRetrievalProbe
{
    IReadOnlyList<EvalRetrievedChunk> Retrieve(
        string questionId,
        IReadOnlySet<string> callerPrincipals,
        int topK);
}
