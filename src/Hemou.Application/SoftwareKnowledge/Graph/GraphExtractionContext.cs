using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;

namespace Hemou.Application.SoftwareKnowledge.Graph;

/// <summary>Input for graph extractors: the repository's files and the service key that owns them by default.</summary>
public sealed record GraphExtractionContext(
    RepoId RepositoryId,
    string RepositoryName,
    CommitSha CommitSha,
    IReadOnlyList<GraphSourceFile> Files,
    CanonicalNodeKey OwningService);