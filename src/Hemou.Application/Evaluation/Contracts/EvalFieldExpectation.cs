namespace Hemou.Application.Evaluation.Contracts;

public sealed record EvalFieldExpectation(
    string RelativePath,
    string DocumentType,
    IReadOnlyDictionary<string, string> ExpectedFields);
