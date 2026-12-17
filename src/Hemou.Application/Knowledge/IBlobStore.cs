using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge;

public interface IBlobStore
{
    Task<BlobDescriptor> PutAsync(Stream content, CancellationToken cancellationToken = default);
    Task<Stream> OpenReadAsync(BlobHash hash, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(BlobHash hash, CancellationToken cancellationToken = default);
    Task DeleteAsync(BlobHash hash, CancellationToken cancellationToken = default);
}
