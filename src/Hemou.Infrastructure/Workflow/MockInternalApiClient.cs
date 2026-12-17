using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class MockInternalApiClient(HttpClient httpClient)
{
    public async Task<Result<string>> GetAsync(
        string relativePath,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        var result = await GetWithETagAsync(relativePath, resolvedBearerToken, cancellationToken);
        return result.IsSuccess
            ? Result.Success(result.Value.Body)
            : Result.Failure<string>(result.Error);
    }

    public async Task<Result<MockInternalApiResponse>> GetWithETagAsync(
        string relativePath,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resolvedBearerToken))
        {
            return Result.Failure<MockInternalApiResponse>(new DomainError(
                "workflow.missing_user_token",
                "User bearer token is required."));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, relativePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resolvedBearerToken);
        return await SendForResponseAsync(request, cancellationToken);
    }

    public async Task<Result<MockInternalApiResponse>> PostWithIdempotencyAsync(
        string relativePath,
        string jsonBody,
        string idempotencyKey,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resolvedBearerToken))
        {
            return Result.Failure<MockInternalApiResponse>(new DomainError(
                "workflow.missing_user_token",
                "User bearer token is required."));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, relativePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resolvedBearerToken);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return await SendForResponseAsync(request, cancellationToken);
    }

    public async Task<Result<MockInternalApiResponse>> PatchWithPreconditionAsync(
        string relativePath,
        string jsonBody,
        string idempotencyKey,
        string ifMatchETag,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resolvedBearerToken))
        {
            return Result.Failure<MockInternalApiResponse>(new DomainError(
                "workflow.missing_user_token",
                "User bearer token is required."));
        }

        using var request = new HttpRequestMessage(HttpMethod.Patch, relativePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resolvedBearerToken);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        request.Headers.TryAddWithoutValidation("If-Match", ifMatchETag);
        request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return await SendForResponseAsync(request, cancellationToken);
    }

    private async Task<Result<MockInternalApiResponse>> SendForResponseAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_unauthorized",
                    "Internal API rejected the user token (401 Unauthorized)."));
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_forbidden",
                    "User lacks required scope in Internal API (403 Forbidden)."));
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_not_found",
                    "Requested enterprise record was not found."));
            }

            if (response.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_precondition_failed",
                    "Target record changed since approval diff was generated (412 Precondition Failed)."));
            }

            if (response.StatusCode == HttpStatusCode.PreconditionRequired)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_precondition_required",
                    "If-Match precondition header is required (428 Precondition Required)."));
            }

            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_idempotency_conflict",
                    "Idempotency-Key conflict: payload does not match original request (422 Unprocessable Entity)."));
            }

            if (!response.IsSuccessStatusCode)
            {
                return Result.Failure<MockInternalApiResponse>(new DomainError(
                    "workflow.upstream_error",
                    $"Internal API returned HTTP {(int)response.StatusCode}."));
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var etag = response.Headers.ETag?.Tag;
            return Result.Success(new MockInternalApiResponse(body, etag));
        }
        catch (HttpRequestException)
        {
            return Result.Failure<MockInternalApiResponse>(new DomainError(
                "workflow.upstream_error",
                "Internal API request failed."));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<MockInternalApiResponse>(new DomainError(
                "workflow.timeout",
                "Internal API request timed out."));
        }
        catch (TimeoutException)
        {
            return Result.Failure<MockInternalApiResponse>(new DomainError(
                "workflow.timeout",
                "Internal API request timed out."));
        }
    }
}
