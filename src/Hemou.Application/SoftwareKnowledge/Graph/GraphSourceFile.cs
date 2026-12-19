using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge.Graph;

/// <summary>One committed repository file offered to graph extractors; <see cref="CommitSha"/> pins its evidence.</summary>
public sealed record GraphSourceFile(RelativePath Path, CommitSha CommitSha, string FileHash, ReadOnlyMemory<byte> Content);