using Hemou.Domain.Knowledge.Formats;

namespace Hemou.Application.Knowledge.Formats;

public interface IContentSniffer
{
    Task<SniffResult> SniffAsync(Stream content, string fileName, CancellationToken cancellationToken = default);
}
