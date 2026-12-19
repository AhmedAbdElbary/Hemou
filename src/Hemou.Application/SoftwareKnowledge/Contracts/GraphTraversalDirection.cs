namespace Hemou.Application.SoftwareKnowledge.Contracts;

/// <summary>
/// Traversal direction over "from depends on to" edges. <see cref="Upstream"/> answers "who is affected if the start
/// node changes" (edges followed backwards); <see cref="Downstream"/> answers "what does the start node depend on".
/// </summary>
public enum GraphTraversalDirection
{
    Upstream,
    Downstream,
    Both
}
