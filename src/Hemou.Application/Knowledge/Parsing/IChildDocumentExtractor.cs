using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Application.Knowledge.Parsing;

public interface IChildDocumentExtractor
{
    Task<ParseWorkerResponse> ExtractAsync(
        Stream content,
        ParseRequest request,
        int depth = 0,
        CancellationToken cancellationToken = default,
        ArchiveLineageBudget? lineageBudget = null);
}
