using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Application.Knowledge.Parsing;

public sealed record ParseWorkerResponse(
    ParseOutcome Outcome,
    IReadOnlyList<ExtractedChildDocument> Children,
    int TotalEntryCount = 0,
    long TotalUncompressedBytes = 0);
