using Hemou.Domain.Knowledge.Chunking;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed class ChunkerRegistry(IEnumerable<IDocumentChunker> chunkers) : IChunkerRegistry
{
    public IDocumentChunker Resolve(string documentType)
    {
        var list = chunkers.ToList();
        var match = list.FirstOrDefault(c =>
            string.Equals(c.DocumentType, documentType, StringComparison.OrdinalIgnoreCase));

        return match ?? list.First(c =>
            string.Equals(c.DocumentType, "Generic", StringComparison.OrdinalIgnoreCase));
    }
}
