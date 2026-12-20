using ByteBard.AsyncAPI.Readers.Interface;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>Defense-in-depth loader: the AsyncAPI reader must never load external references itself.</summary>
public sealed class DenyingAsyncApiStreamLoader : IStreamLoader
{
    public Stream Load(Uri baseUri, Uri uri) => throw Denied(uri);

    public Task<Stream> LoadAsync(Uri baseUri, Uri uri) => throw Denied(uri);

    private static ContractResolutionException Denied(Uri uri) =>
        new(ContractResolutionFailure.UriScheme, $"External reference loading is disabled ('{uri}').");
}
