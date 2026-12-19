using Hemou.Domain.SoftwareKnowledge.Graph;

namespace Hemou.Application.SoftwareKnowledge.Graph;

public sealed record RebuildRepositoryGraphSliceOutcome(GraphSliceWriteStatus Status, int NodeCount, int EdgeCount);