using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public interface IQueryRouter
{
    QueryRoutingPlan Route(string query, RetrievalFilter? filter = null);
}
