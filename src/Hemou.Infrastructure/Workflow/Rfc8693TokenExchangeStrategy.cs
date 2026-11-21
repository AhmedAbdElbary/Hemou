using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.SharedKernel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Workflow;

public sealed class Rfc8693TokenExchangeStrategy(
    HttpClient httpClient,
    IOptions<ToolsOptions> options,
    ILogger<Rfc8693TokenExchangeStrategy> logger) : IUserTokenExchangeStrategy
{
    private const string GrantType = "urn:ietf:params:oauth:grant-type:token-exchange";
    private const string SubjectTokenType = "urn:ietf:params:oauth:token-type:access_token";

    public async Task<Result<string>> ResolveTokenAsync(
        string userAccessToken,
        string targetAudience,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userAccessToken))
        {
            return Result.Failure<string>(
                new DomainError("workflow.missing_user_token", "User bearer token is required."));
        }

        var opts = options.Value;
        if (string.IsNullOrWhiteSpace(opts.TokenExchangeEndpoint))
        {
            return Result.Failure<string>(
                new DomainError("workflow.token_exchange_unconfigured", "TokenExchangeEndpoint is not configured for RFC 8693 exchange."));
        }

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("grant_type", GrantType),
            new("subject_token", userAccessToken),
            new("subject_token_type", SubjectTokenType),
            new("audience", targetAudience)
        };

        if (!string.IsNullOrWhiteSpace(opts.TokenExchangeClientId))
            formFields.Add(new("client_id", opts.TokenExchangeClientId));
        if (!string.IsNullOrWhiteSpace(opts.TokenExchangeClientSecret))
            formFields.Add(new("client_secret", opts.TokenExchangeClientSecret));

        using var request = new HttpRequestMessage(HttpMethod.Post, opts.TokenExchangeEndpoint)
        {
            Content = new FormUrlEncodedContent(formFields)
        };

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "RFC 8693 token exchange failed with HTTP {StatusCode} for audience {Audience}.",
                    (int)response.StatusCode,
                    targetAudience);

                return Result.Failure<string>(new DomainError(
                    "workflow.upstream_error",
                    $"Token exchange failed with status {(int)response.StatusCode}."));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!doc.RootElement.TryGetProperty("access_token", out var tokenElement) ||
                tokenElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(tokenElement.GetString()))
            {
                return Result.Failure<string>(new DomainError(
                    "workflow.upstream_error",
                    "Token exchange response did not contain an access_token."));
            }

            return Result.Success(tokenElement.GetString()!);
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("RFC 8693 token exchange HTTP request failed for audience {Audience}.", targetAudience);
            return Result.Failure<string>(new DomainError(
                "workflow.upstream_error",
                "Token exchange HTTP request failed."));
        }
        catch (JsonException)
        {
            logger.LogWarning("RFC 8693 token exchange returned invalid JSON for audience {Audience}.", targetAudience);
            return Result.Failure<string>(new DomainError(
                "workflow.upstream_error",
                "Token exchange returned invalid JSON."));
        }
    }
}
