using Hemou.Application.Knowledge.Ocr;
using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public interface IIngestionAiProviderRouter
{
    ValueTask<IEmbeddingGenerator<string, Embedding<float>>> ResolveEmbeddingGeneratorAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default);

    ValueTask<IChatClient?> ResolveExtractionChatClientAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default);

    ValueTask<IOcrService> ResolveOcrServiceAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default);
}
