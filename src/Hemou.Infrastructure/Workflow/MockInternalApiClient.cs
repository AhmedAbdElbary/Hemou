using System.Net;
using System.Net.Http.Headers;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class MockInternalApiClient(HttpClient httpClient)
{
    public async Task<Result<string>> GetAsync(
        string relativePath,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resolvedBearerToken))
        {
            return Result.Failure<string>(new DomainError(
                "workflow.missing_user_token",
                "User bearer token is required."));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, relativePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resolvedBearerToken);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return Result.Failure<string>(new DomainError(
                    "workflow.upstream_unauthorized",
                    "Internal API rejected the user token (401 Unauthorized)."));
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return Result.Failure<string>(new DomainError(
                    "workflow.upstream_forbidden",
                    "User lacks required scope in Internal API (403 Forbidden)."));
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Result.Failure<string>(new DomainError(
                    "workflow.upstream_not_found",
                    "Requested enterprise record was not found."));
            }

            if (!response.IsSuccessStatusCode)
            {
                return Result.Failure<string>(new DomainError(
                    "workflow.upstream_error",
                    $"Internal API returned HTTP {(int)response.StatusCode}."));
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return Result.Success(body);
        }
        catch (HttpRequestException)
        {
            return Result.Failure<string>(new DomainError(
                "workflow.upstream_error",
                "Internal API request failed."));
        }
    }
}
