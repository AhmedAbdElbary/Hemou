using Hemou.Application.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class PassThroughTokenExchangeStrategy : IUserTokenExchangeStrategy
{
    public Task<Result<string>> ResolveTokenAsync(
        string userAccessToken,
        string targetAudience,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userAccessToken))
        {
            return Task.FromResult(Result.Failure<string>(
                new DomainError("workflow.missing_user_token", "User bearer token is required.")));
        }

        return Task.FromResult(Result.Success(userAccessToken));
    }
}
