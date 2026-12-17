namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record CodeUnitChunkPayloadV1(
    int Ordinal,
    string Content,
    int TokenCount,
    int StartLine,
    int EndLine,
    string? SymbolName);
