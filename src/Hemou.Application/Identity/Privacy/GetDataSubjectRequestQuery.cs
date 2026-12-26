using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed record GetDataSubjectRequestQuery(Guid RequestId)
    : IQuery<Result<DataSubjectRequestDto>>;
