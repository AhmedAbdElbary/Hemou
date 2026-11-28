namespace Hemou.Application.Evaluation.Contracts;

public sealed record EvalRetrievedChunk(
    string Key,
    string Text,
    double Score);
