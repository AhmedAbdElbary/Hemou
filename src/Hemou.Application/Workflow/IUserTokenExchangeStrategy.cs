using Hemou.SharedKernel;

namespace Hemou.Application.Workflow;

public interface IUserTokenExchangeStrategy
{
    Task<Result<string>> ResolveTokenAsync(
        string userAccessToken,
        string targetAudience,
        CancellationToken cancellationToken = default);
}
