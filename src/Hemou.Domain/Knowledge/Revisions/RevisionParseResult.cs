namespace Hemou.Domain.Knowledge.Revisions;

public sealed record RevisionParseResult(
    bool IsRecognized,
    int KindRank,
    int OrderValue,
    string NormalizedLabel);
