using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge;

/// <summary>
/// Plug-in seam for every ingestion source across Track A and Track B.
/// </summary>
public interface IKnowledgeSourceConnector
{
    KnowledgeSourceKind SupportedKind { get; }
    string ConnectorName { get; }

    IAsyncEnumerable<KnowledgeDocument> FetchDocumentsAsync(
        string sourceConfigJson,
        CancellationToken cancellationToken = default);
}
