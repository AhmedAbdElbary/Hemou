using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Application.Retrieval;

public interface IMetadataQueryReadStore
{
    Task<IReadOnlyList<StructuredMetadataRowDto>> QueryAsync(
        StructuredMetadataReadRequest request,
        CancellationToken cancellationToken = default);
}
