using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Domain.Knowledge.Chunking;

public interface IDocumentChunker
{
    string DocumentType { get; }

    IReadOnlyList<ChunkDraft> Chunk(
        ParsedDocument document,
        ChunkingBudget budget,
        string title,
        IReadOnlyDictionary<string, string>? metadata = null);
}
