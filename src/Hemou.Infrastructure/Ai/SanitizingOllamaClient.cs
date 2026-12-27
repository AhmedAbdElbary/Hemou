using System.Net;
using System.Runtime.CompilerServices;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models.Exceptions;

namespace Hemou.Infrastructure.Ai;

/// <summary>
/// Wraps a router-created <see cref="OllamaApiClient"/> so upstream error text carried by <see cref="OllamaException"/>
/// (raw HTTP 400 bodies or in-stream error lines) never reaches callers or logs; only the status and a safe message remain.
/// </summary>
public sealed class SanitizingOllamaClient(OllamaApiClient inner, string? credential)
    : IChatClient, IEmbeddingGenerator<string, Embedding<float>>
{
    private const string Operation = "External Ollama provider";

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await ((IChatClient)inner).GetResponseAsync(messages, options, cancellationToken);
        }
        catch (OllamaException ex)
        {
            throw Sanitize(ex);
        }
        catch (HttpRequestException ex)
        {
            throw Sanitize(ex);
        }
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var enumerator = ((IChatClient)inner)
            .GetStreamingResponseAsync(messages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            ChatResponseUpdate update;
            try
            {
                if (!await enumerator.MoveNextAsync())
                    yield break;

                update = enumerator.Current;
            }
            catch (OllamaException ex)
            {
                throw Sanitize(ex);
            }
            catch (HttpRequestException ex)
            {
                throw Sanitize(ex);
            }

            yield return update;
        }
    }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await ((IEmbeddingGenerator<string, Embedding<float>>)inner).GenerateAsync(values, options, cancellationToken);
        }
        catch (OllamaException ex)
        {
            throw Sanitize(ex);
        }
        catch (HttpRequestException ex)
        {
            throw Sanitize(ex);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() => inner.Dispose();

    // OllamaSharp raises OllamaException only for HTTP 400 bodies and in-stream error lines; other statuses surface as
    // HttpRequestException carrying just the status code.
    private HttpRequestException Sanitize(OllamaException ex) => ex is ResponseError
        ? new HttpRequestException(UpstreamErrorSanitizer.Scrub($"{Operation} returned an in-stream error.", credential))
        : UpstreamErrorSanitizer.CreateException(Operation, HttpStatusCode.BadRequest, null, credential);

    // EnsureSuccessStatusCode embeds the upstream-controlled ReasonPhrase in the message, so keep only the numeric status.
    private HttpRequestException Sanitize(HttpRequestException ex) => new(
        UpstreamErrorSanitizer.Scrub($"{Operation} request failed with HTTP {(int?)ex.StatusCode ?? 0}.", credential),
        null,
        ex.StatusCode);
}
