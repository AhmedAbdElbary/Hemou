namespace Hemou.Domain.Knowledge.Chunking;

public interface IChunkerRegistry
{
    IDocumentChunker Resolve(string documentType);
}
