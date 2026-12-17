namespace Hemou.Application.Conversation;

public sealed record PackedEvidenceChunk(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? Revision,
    string? Clause,
    int? Page,
    string Content,
    string CitationHeader);
