using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Security;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ocr;

/// <summary>
/// Generic JSON-based external HTTP OCR client.
/// Sends POST JSON { fileName, mimeType, languages, contentBase64 } and parses { text, pages }.
/// </summary>
public sealed class ExternalHttpOcrService(
    HttpClient httpClient,
    AdminAiProviderDto provider,
    ISecretResolver secretResolver,
    IOptions<OcrOptions> ocrOptions) : IOcrService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public bool IsEnabled => provider.IsActive;

    public async Task<OcrResult> RecognizeAsync(
        Stream content,
        OcrRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        var opts = ocrOptions.Value;
        if (!IsEnabled)
            return OcrResult.Disabled();

        if (request.PageCount > opts.MaxPages)
            return OcrResult.Failed($"Document page count ({request.PageCount}) exceeds OCR MaxPages ({opts.MaxPages}).");

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await content.CopyToAsync(ms, cancellationToken);
            bytes = ms.ToArray();
        }

        var effectiveTimeoutSeconds = Math.Min(
            opts.PerDocumentTimeoutSeconds,
            Math.Max(1, request.PageCount) * opts.PerPageTimeoutSeconds);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeoutSeconds));

        var languages = request.Languages is { Count: > 0 } ? request.Languages : opts.Languages;
        var payload = new
        {
            fileName = request.FileName,
            mimeType = string.IsNullOrWhiteSpace(request.MimeType) ? "application/octet-stream" : request.MimeType,
            languages,
            contentBase64 = Convert.ToBase64String(bytes)
        };

        var endpointUri = new Uri(provider.Endpoint);
        var sanitizedUri = ExternalEndpointValidator.SanitizeUri(endpointUri);

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };

        var secret = ApplyAuth(httpReq);

        using var resp = await httpClient.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
        if (!resp.IsSuccessStatusCode)
        {
            var errorBody = await BoundedResponseReader.ReadErrorPrefixAsync(resp.Content, httpClient.MaxResponseContentBufferSize, timeoutCts.Token);
            throw UpstreamErrorSanitizer.CreateException(
                $"External OCR endpoint '{sanitizedUri}'",
                resp.StatusCode,
                errorBody,
                secret);
        }

        var body = await BoundedResponseReader.ReadAsStringAsync(resp.Content, httpClient.MaxResponseContentBufferSize, timeoutCts.Token);
        var parsed = JsonSerializer.Deserialize<OcrHttpResponse>(body, JsonOptions);
        var pages = parsed?.Pages ?? (string.IsNullOrWhiteSpace(parsed?.Text)
            ? []
            : [new OcrPageText(1, parsed.Text)]);

        return OcrResult.Success(pages);
    }

    private string? ApplyAuth(HttpRequestMessage req)
    {
        if (string.Equals(provider.AuthScheme, "none", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(provider.SecretRef))
        {
            return null;
        }

        var secret = secretResolver.Resolve(provider.SecretRef).Reveal();
        switch (provider.AuthScheme)
        {
            case "api-key":
                req.Headers.Add("api-key", secret);
                break;
            case "custom-header" when !string.IsNullOrWhiteSpace(provider.AuthHeaderName):
                req.Headers.Add(provider.AuthHeaderName, secret);
                break;
            default:
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
                break;
        }

        return secret;
    }
}
