using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hemou.Application.Admin;
using Hemou.Application.Security;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Ai;

public sealed class AiProviderConnectionProbe(
    IHttpClientFactory httpClientFactory,
    IExternalEndpointValidator endpointValidator,
    ISecretResolver secretResolver,
    IOptions<AiProviderOptions> globalAiOptions,
    IOptions<ExternalAiOptions> externalAiOptions) : IAiProviderConnectionProbe
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AdminAiProviderTestConnectionResult> TestConnectionAsync(
        AdminAiProviderDto provider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var sw = Stopwatch.StartNew();

        Uri? validatedUri;
        if (provider.IsExternal)
        {
            if (!endpointValidator.TryValidate(provider.Endpoint, out validatedUri, out _) || validatedUri is null)
            {
                return new AdminAiProviderTestConnectionResult(
                    "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "endpoint_blocked");
            }
        }
        else if (!Uri.TryCreate(provider.Endpoint, UriKind.Absolute, out validatedUri) || validatedUri is null)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "endpoint_blocked");
        }

        string? resolvedKey = null;
        if (!string.Equals(provider.AuthScheme, "none", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(provider.SecretRef))
        {
            try
            {
                resolvedKey = secretResolver.Resolve(provider.SecretRef).Reveal();
            }
            catch (SecretResolutionException)
            {
                return new AdminAiProviderTestConnectionResult(
                    "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "secret_unresolved");
            }
        }

        var timeoutSeconds = Math.Clamp(externalAiOptions.Value.TimeoutSeconds, 1, 30);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        var clientName = provider.IsExternal ? ExternalAiHttpClientFactory.ClientName : "HemouAi";
        var httpClient = httpClientFactory.CreateClient(clientName);

        try
        {
            if (provider.SupportsEmbeddings)
                return await ProbeEmbeddingAsync(httpClient, validatedUri, provider, resolvedKey, sw, cts.Token);

            if (provider.SupportsExtraction)
                return await ProbeExtractionAsync(httpClient, validatedUri, provider, resolvedKey, sw, cts.Token);

            return await ProbeOcrOrGenericAsync(httpClient, validatedUri, provider, resolvedKey, sw, cts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "timeout");
        }
        catch (HttpRequestException ex)
        {
            var errorCode = ClassifyHttpException(ex);
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: errorCode);
        }
        catch (JsonException)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "upstream_error");
        }
        catch (Exception)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "upstream_error");
        }
    }

    private static string ClassifyHttpException(HttpRequestException ex)
    {
        if (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return "unauthorized";

        if (ex.StatusCode == HttpStatusCode.TooManyRequests)
            return "rate_limited";

        if (ex.Message.Contains("blocked", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("redirect", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "endpoint_blocked";
        }

        return "upstream_error";
    }

    private static string ClassifyStatusCode(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "unauthorized",
        HttpStatusCode.TooManyRequests => "rate_limited",
        _ => "upstream_error"
    };

    private static void ApplyAuth(HttpRequestMessage req, AdminAiProviderDto provider, string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey) || string.Equals(provider.AuthScheme, "none", StringComparison.Ordinal))
            return;

        switch (provider.AuthScheme)
        {
            case "api-key":
                req.Headers.Add("api-key", apiKey);
                break;
            case "custom-header" when !string.IsNullOrWhiteSpace(provider.AuthHeaderName):
                req.Headers.Add(provider.AuthHeaderName, apiKey);
                break;
            default:
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                break;
        }
    }

    private static int? TryExtractEmbeddingDimensions(string json, bool isOllama)
    {
        using var doc = JsonDocument.Parse(json);
        if (isOllama)
        {
            if (doc.RootElement.TryGetProperty("embeddings", out var embeddingsEl) &&
                embeddingsEl.ValueKind == JsonValueKind.Array &&
                embeddingsEl.GetArrayLength() > 0)
            {
                var first = embeddingsEl[0];
                if (first.ValueKind == JsonValueKind.Array)
                    return first.GetArrayLength();
            }

            if (doc.RootElement.TryGetProperty("embedding", out var singleEl) &&
                singleEl.ValueKind == JsonValueKind.Array)
            {
                return singleEl.GetArrayLength();
            }

            return null;
        }

        if (doc.RootElement.TryGetProperty("data", out var dataEl) &&
            dataEl.ValueKind == JsonValueKind.Array &&
            dataEl.GetArrayLength() > 0 &&
            dataEl[0].TryGetProperty("embedding", out var embEl) &&
            embEl.ValueKind == JsonValueKind.Array)
        {
            return embEl.GetArrayLength();
        }

        return null;
    }

    private async Task<AdminAiProviderTestConnectionResult> ProbeEmbeddingAsync(
        HttpClient httpClient,
        Uri baseUri,
        AdminAiProviderDto provider,
        string? apiKey,
        Stopwatch sw,
        CancellationToken ct)
    {
        var isOllama = string.Equals(provider.Provider, "Ollama", StringComparison.OrdinalIgnoreCase);
        var isAzure = string.Equals(provider.Provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase);

        var baseStr = baseUri.ToString().TrimEnd('/');
        Uri requestUri;
        if (isOllama)
        {
            requestUri = new Uri(baseStr + "/api/embed");
        }
        else if (isAzure)
        {
            var deployment = string.IsNullOrWhiteSpace(provider.DeploymentName) ? provider.Model : provider.DeploymentName;
            var apiVersion = globalAiOptions.Value.ApiVersion;
            requestUri = new Uri($"{baseStr}/openai/deployments/{Uri.EscapeDataString(deployment)}/embeddings?api-version={Uri.EscapeDataString(apiVersion)}");
        }
        else
        {
            requestUri = new Uri(baseStr + "/v1/embeddings");
        }

        var payload = JsonSerializer.Serialize(new { model = provider.Model, input = new[] { "ping" } }, JsonOptions);
        using var req = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        ApplyAuth(req, provider, apiKey);

        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: ClassifyStatusCode(resp.StatusCode));
        }

        var body = await BoundedResponseReader.ReadAsStringAsync(resp.Content, httpClient.MaxResponseContentBufferSize, ct);
        var dims = TryExtractEmbeddingDimensions(body, isOllama);
        if (dims is null)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: "upstream_error");
        }

        if (provider.EmbeddingDimensions.HasValue && dims.Value != provider.EmbeddingDimensions.Value)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, Dimensions: dims.Value, ErrorCode: "dimension_mismatch");
        }

        return new AdminAiProviderTestConnectionResult(
            "ok", sw.ElapsedMilliseconds, provider.Model, Dimensions: dims.Value);
    }

    private async Task<AdminAiProviderTestConnectionResult> ProbeExtractionAsync(
        HttpClient httpClient,
        Uri baseUri,
        AdminAiProviderDto provider,
        string? apiKey,
        Stopwatch sw,
        CancellationToken ct)
    {
        var baseStr = baseUri.ToString().TrimEnd('/');
        HttpRequestMessage req;

        if (string.Equals(provider.Provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase))
        {
            var deployment = string.IsNullOrWhiteSpace(provider.DeploymentName) ? provider.Model : provider.DeploymentName;
            var apiVersion = globalAiOptions.Value.ApiVersion;
            var uri = new Uri($"{baseStr}/openai/deployments/{Uri.EscapeDataString(deployment)}/chat/completions?api-version={Uri.EscapeDataString(apiVersion)}");
            var payload = JsonSerializer.Serialize(new
            {
                model = provider.Model,
                messages = new[] { new { role = "user", content = "ping" } },
                max_tokens = 1
            }, JsonOptions);
            req = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        }
        else if (string.Equals(provider.Provider, "Ollama", StringComparison.OrdinalIgnoreCase))
        {
            req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseStr + "/api/tags"));
        }
        else
        {
            req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseStr + "/v1/models"));
        }

        using (req)
        {
            ApplyAuth(req, provider, apiKey);
            using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new AdminAiProviderTestConnectionResult(
                    "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: ClassifyStatusCode(resp.StatusCode));
            }
        }

        return new AdminAiProviderTestConnectionResult("ok", sw.ElapsedMilliseconds, provider.Model);
    }

    private async Task<AdminAiProviderTestConnectionResult> ProbeOcrOrGenericAsync(
        HttpClient httpClient,
        Uri baseUri,
        AdminAiProviderDto provider,
        string? apiKey,
        Stopwatch sw,
        CancellationToken ct)
    {
        var baseStr = baseUri.ToString().TrimEnd('/');
        var probeUri = provider.Provider switch
        {
            "Ollama" => new Uri(baseStr + "/api/tags"),
            "OpenAI" or "OpenAICompatible" when !provider.SupportsOcr => new Uri(baseStr + "/v1/models"),
            _ => baseUri
        };

        var method = provider.SupportsOcr || string.Equals(provider.Provider, "ExternalOcrHttp", StringComparison.OrdinalIgnoreCase)
            ? HttpMethod.Head
            : HttpMethod.Get;

        using var req = new HttpRequestMessage(method, probeUri);
        ApplyAuth(req, provider, apiKey);
        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        if (method == HttpMethod.Head && resp.StatusCode == HttpStatusCode.MethodNotAllowed)
        {
            using var getReq = new HttpRequestMessage(HttpMethod.Get, probeUri);
            ApplyAuth(getReq, provider, apiKey);
            using var getResp = await httpClient.SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!getResp.IsSuccessStatusCode)
            {
                return new AdminAiProviderTestConnectionResult(
                    "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: ClassifyStatusCode(getResp.StatusCode));
            }

            return new AdminAiProviderTestConnectionResult("ok", sw.ElapsedMilliseconds, provider.Model);
        }

        if (!resp.IsSuccessStatusCode)
        {
            return new AdminAiProviderTestConnectionResult(
                "failed", sw.ElapsedMilliseconds, provider.Model, ErrorCode: ClassifyStatusCode(resp.StatusCode));
        }

        return new AdminAiProviderTestConnectionResult("ok", sw.ElapsedMilliseconds, provider.Model);
    }
}
