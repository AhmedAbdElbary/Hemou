using Microsoft.OpenApi;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>Defense-in-depth loader: the OpenAPI reader must never load external references itself.</summary>
public sealed class DenyingOpenApiStreamLoader : IStreamLoader
{
    public Task<Stream> LoadAsync(Uri baseUrl, Uri uri, CancellationToken cancellationToken = default) =>
        throw new ContractResolutionException(
            ContractResolutionFailure.UriScheme,
            $"External reference loading is disabled ('{uri}').");
}
