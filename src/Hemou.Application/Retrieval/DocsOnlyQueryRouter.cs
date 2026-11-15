using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public sealed class DocsOnlyQueryRouter : IQueryRouter
{
    public const string DefaultProfile = "docs";

    public QueryRoutingPlan Route(string query, RetrievalFilter? filter = null) =>
        new(DefaultProfile, filter ?? RetrievalFilter.Default, UseStructuredQuery: false);
}
