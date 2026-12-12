using System.Net.Http.Headers;
using System.Text.Json;
using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Ocr;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ocr;

public sealed class HttpOcrService : IOcrService, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly IOptions<OcrOptions> _options;
    private readonly IAdminConfigurationSnapshotProvider? _snapshotProvider;
    private readonly SemaphoreSlim _semaphore;

    public HttpOcrService(
        HttpClient httpClient,
        IOptions<OcrOptions> options,
        IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    {
        _httpClient = httpClient;
        _options = options;
        _snapshotProvider = snapshotProvider;
        var concurrency = Math.Max(1, options.Value.Concurrency);
        _semaphore = new SemaphoreSlim(concurrency, concurrency);
    }

    public bool IsEnabled => _snapshotProvider?.Current.Settings?.OcrEnabled ?? _options.Value.Enabled;

    public async Task<OcrResult> RecognizeAsync(
        Stream content,
        OcrRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        var opts = _options.Value;
        if (!IsEnabled)
            return OcrResult.Disabled();

        if (request.PageCount > opts.MaxPages)
            return OcrResult.Failed($"Document page count ({request.PageCount}) exceeds OCR MaxPages ({opts.MaxPages}).");

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            var effectiveTimeoutSeconds = Math.Min(
                opts.PerDocumentTimeoutSeconds,
                Math.Max(1, request.PageCount) * opts.PerPageTimeoutSeconds);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeoutSeconds));

            using var form = new MultipartFormDataContent();
            using var fileContent = new StreamContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(
                string.IsNullOrWhiteSpace(request.MimeType) ? "application/octet-stream" : request.MimeType);
            form.Add(fileContent, "file", request.FileName);

            var liveLanguages = _snapshotProvider?.Current.Settings?.OcrLanguages;
            var configuredLanguages = liveLanguages is { Count: > 0 } ? liveLanguages : opts.Languages;
            var langs = request.Languages is { Count: > 0 }
                ? string.Join("+", request.Languages)
                : string.Join("+", configuredLanguages);
            form.Add(new StringContent(langs), "languages");

            var endpoint = opts.Endpoint.TrimEnd('/') + "/ocr";
            using var response = await _httpClient.PostAsync(endpoint, form, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return OcrResult.Failed($"OCR service returned HTTP {(int)response.StatusCode}.");
            }

            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            if (string.IsNullOrWhiteSpace(json))
                return OcrResult.Failed("OCR service returned an empty response.");

            var parsed = JsonSerializer.Deserialize<OcrHttpResponse>(json, JsonOptions);
            if (parsed is null)
                return OcrResult.Failed("OCR service returned invalid JSON.");

            if (parsed.Pages is { Count: > 0 })
                return OcrResult.Success(parsed.Pages);

            if (!string.IsNullOrWhiteSpace(parsed.Text))
                return OcrResult.Success([new OcrPageText(1, parsed.Text)]);

            return OcrResult.Success([]);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OcrResult.Failed("OCR recognition timed out.");
        }
        catch (HttpRequestException ex)
        {
            return OcrResult.Failed($"OCR service request failed: {ex.Message}");
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public void Dispose() => _semaphore.Dispose();
}
