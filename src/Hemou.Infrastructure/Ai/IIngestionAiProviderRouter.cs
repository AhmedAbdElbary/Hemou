using Hemou.Application.Knowledge.Ocr;
using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public interface IIngestionAiProviderRouter
{
    IEmbeddingGenerator<string, Embedding<float>> ResolveEmbeddingGenerator(
        string? profileName,
        string? sourceName,
        Guid? documentId = null);

    IChatClient? ResolveExtractionChatClient(
        string? profileName,
        string? sourceName,
        Guid? documentId = null);

    IOcrService ResolveOcrService(
        string? profileName,
        string? sourceName,
        Guid? documentId = null);
}
