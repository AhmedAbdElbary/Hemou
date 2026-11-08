using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record GetIngestionJobQuery(Guid JobId) : IQuery<IngestionJobDto?>;
