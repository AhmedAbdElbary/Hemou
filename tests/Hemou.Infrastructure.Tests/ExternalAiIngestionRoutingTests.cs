using System.Data.Common;
using System.Net;
using System.Text;
using System.Text.Json;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.Security;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Resilience;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;

namespace Hemou.Infrastructure.Tests;

public sealed class ExternalAiIngestionRoutingTests
{
    [Theory]
    [InlineData(false, DataClassification.Public)]
    [InlineData(true, DataClassification.Confidential)]
    [InlineData(true, DataClassification.Restricted)]
    public async Task EgressDenied_SendsZeroRequestsToExternalEndpoint_AndFallsBackOrDenies(
        bool allowEgress,
        DataClassification classification)
    {
        const string envVar = "HEMOU_TEST_ROUTING_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-test-routing-key-12345");
        try
        {
            var fakeHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            var snapshot = CreateSnapshot(
                allowEgress,
                classification,
                embeddingDims: 1024,
                providerDims: 1024,
                secretRef: $"env:{envVar}");

            var audits = new List<ExternalAiIngestionAuditedV1>();
            var localEmbedder = new CountingLocalEmbeddingGenerator(1024);
            var router = CreateRouter(snapshot, fakeHandler, localEmbedder, globalDims: 1024, audits: audits);

            // Matching dimensions -> falls back to local with 0 external HTTP calls
            var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            var res = await gen.GenerateAsync(["test"]);
            Assert.Single(res);
            Assert.Equal(0, fakeHandler.CallCount);
            Assert.Equal(1, localEmbedder.CallCount);
            Assert.Contains(audits, a => a.Outcome == "FallbackLocal");

            // Mismatched dimensions -> fails closed (Deny) with 0 external HTTP calls and 0 local calls
            var mismatchedRouter = CreateRouter(snapshot, fakeHandler, localEmbedder, globalDims: 768, audits: audits);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await mismatchedRouter.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
            Assert.Equal(0, fakeHandler.CallCount);
            Assert.Contains(audits, a => a.Outcome == "Denied");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Theory]
    [InlineData("OpenAI", "bearer", null, "Authorization", "Bearer sk-test-provider-key")]
    [InlineData("OpenAICompatible", "bearer", null, "Authorization", "Bearer sk-test-provider-key")]
    [InlineData("AzureOpenAI", "api-key", null, "api-key", "sk-test-provider-key")]
    public async Task ExternalEmbeddingAndExtraction_CallsProviderWithExpectedAuth_AndEmitsAudit(
        string providerKind,
        string authScheme,
        string? authHeaderName,
        string expectedHeader,
        string expectedHeaderValue)
    {
        const string envVar = "HEMOU_TEST_PROVIDER_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-test-provider-key");
        try
        {
            var fakeHandler = new RecordingHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("/embeddings", StringComparison.Ordinal))
                {
                    var body = JsonSerializer.Serialize(new
                    {
                        model = "embed-1",
                        data = new[] { new { index = 0, embedding = new[] { 0.1f, 0.2f, 0.3f, 0.4f } } }
                    });
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(body, Encoding.UTF8, "application/json")
                    };
                }

                var chatBody = JsonSerializer.Serialize(new
                {
                    model = "gpt-4o-mini",
                    choices = new[] { new { index = 0, message = new { role = "assistant", content = "{\"value\":\"P-101\"}" }, finish_reason = "stop" } },
                    usage = new { prompt_tokens = 12, completion_tokens = 5, total_tokens = 17 }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(chatBody, Encoding.UTF8, "application/json")
                };
            });

            var snapshot = CreateSnapshot(
                allowEgress: true,
                DataClassification.Public,
                embeddingDims: 4,
                providerDims: 4,
                secretRef: $"env:{envVar}",
                providerKind: providerKind,
                authScheme: authScheme,
                authHeaderName: authHeaderName);

            var audits = new List<ExternalAiIngestionAuditedV1>();
            var router = CreateRouter(snapshot, fakeHandler, new CountingLocalEmbeddingGenerator(4), globalDims: 4, audits: audits);

            var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            var embResult = await gen.GenerateAsync(["pump P-101"]);
            Assert.Single(embResult);
            Assert.Equal(4, embResult[0].Vector.Length);

            var chat = (await router.ResolveExtractionChatClientAsync("prof-1", "src-1"))!;
            var chatResult = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Extract tag")]);
            Assert.Contains("P-101", chatResult.Text);

            Assert.Equal(2, fakeHandler.Requests.Count);
            foreach (var r in fakeHandler.Requests)
            {
                Assert.True(r.Headers.TryGetValues(expectedHeader, out var vals));
                Assert.Equal(expectedHeaderValue, vals.Single());
            }

            Assert.Equal(2, audits.Count(a => a.Outcome == "Allowed"));
            Assert.Contains(audits, a => a.Stage == "Extraction" && a.InputTokens == 12 && a.OutputTokens == 5);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task ExternalOcrHttp_RecognizesPagesWithCustomHeader()
    {
        const string envVar = "HEMOU_TEST_OCR_KEY";
        Environment.SetEnvironmentVariable(envVar, "ocr-secret-token");
        try
        {
            var fakeHandler = new RecordingHandler(_ =>
            {
                var body = JsonSerializer.Serialize(new
                {
                    pages = new[] { new { pageNumber = 1, text = "Scanned pump P-909" } }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            });

            var snapshot = new AdminConfigurationSnapshot(
                1,
                [new AdminSourceDto("src-1", "Document", ".", "prof-1", ["group:eng"], true, DateTimeOffset.UtcNow, true, DataClassification.Internal, PiiRedactionBeforeExternal: false)],
                [],
                [],
                [],
                null,
                [new AdminAiProviderDto("ocr-ext", "Ocr", "ExternalOcrHttp", "https://ocr.example.com/v1/recognize", "ocr-v1", null, $"env:{envVar}", true, true, SupportsOcr: true, AuthScheme: "custom-header", AuthHeaderName: "X-Custom-Ocr-Key", IsExternal: true)],
                [new AdminIndexProfileDto("prof-1", "embed", 1024, "english", 400, 600, 50, OcrProviderId: "ocr-ext")]);

            var audits = new List<ExternalAiIngestionAuditedV1>();
            var router = CreateRouter(snapshot, fakeHandler, new CountingLocalEmbeddingGenerator(1024), globalDims: 1024, audits: audits);

            var ocr = await router.ResolveOcrServiceAsync("prof-1", "src-1");
            await using var ms = new MemoryStream([1, 2, 3, 4]);
            var result = await ocr.RecognizeAsync(ms, new OcrRequest("scan.png", "image/png", 1, null));

            Assert.True(result.Succeeded);
            Assert.Single(result.Pages);
            Assert.Equal("Scanned pump P-909", result.Pages[0].Text);
            Assert.True(fakeHandler.Requests.Single().Headers.TryGetValues("X-Custom-Ocr-Key", out var vals));
            Assert.Equal("ocr-secret-token", vals.Single());
            Assert.Contains(audits, a => a.Stage == "Ocr" && a.Outcome == "Allowed");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task ExternalProvider_Retries429ThenSucceeds_AndOpensCircuitOn5xx()
    {
        const string envVar = "HEMOU_TEST_RESILIENCE_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-resilience-test");
        try
        {
            var attempt = 0;
            var retryHandler = new RecordingHandler(_ =>
            {
                attempt++;
                if (attempt == 1)
                    return new HttpResponseMessage(HttpStatusCode.TooManyRequests);

                var body = JsonSerializer.Serialize(new
                {
                    model = "embed-1",
                    data = new[] { new { index = 0, embedding = new[] { 1f, 0f, 0f, 0f } } }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            });

            var snapshot = CreateSnapshot(true, DataClassification.Public, 4, 4, $"env:{envVar}");
            var pipelines = new HemouResiliencePipelines(Options.Create(new ResilienceOptions
            {
                RetryCount = 2,
                BaseDelayMs = 5,
                CircuitBreakerFailureRatio = 0.5,
                BreakDurationSeconds = 30,
                RequestTimeoutSeconds = 10
            }));

            var router = CreateRouter(snapshot, retryHandler, new CountingLocalEmbeddingGenerator(4), 4, pipelines: pipelines);
            var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            var ok = await gen.GenerateAsync(["retry-test"]);
            Assert.Single(ok);
            Assert.Equal(2, attempt);

            // 5xx opens circuit
            var failHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
            var failRouter = CreateRouter(
                snapshot,
                failHandler,
                new CountingLocalEmbeddingGenerator(4),
                4,
                pipelines: new HemouResiliencePipelines(Options.Create(new ResilienceOptions
                {
                    RetryCount = 0,
                    BaseDelayMs = 5,
                    CircuitBreakerFailureRatio = 0.5,
                    BreakDurationSeconds = 30,
                    RequestTimeoutSeconds = 10
                })));

            var failGen = await failRouter.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            for (var i = 0; i < 3; i++)
                await Assert.ThrowsAsync<HttpRequestException>(() => failGen.GenerateAsync(["fail"]));

            var callsBefore = failHandler.CallCount;
            await Assert.ThrowsAsync<BrokenCircuitException>(() => failGen.GenerateAsync(["short-circuit"]));
            Assert.Equal(callsBefore, failHandler.CallCount);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task BatchEmbeddingService_DimensionMismatch_ThrowsWithoutReturningVectors()
    {
        const string envVar = "HEMOU_TEST_DIM_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-dim-test");
        try
        {
            var fakeHandler = new RecordingHandler(_ =>
            {
                var body = JsonSerializer.Serialize(new
                {
                    model = "embed-1",
                    data = new[] { new { index = 0, embedding = new[] { 1f, 2f, 3f } } }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            });

            var snapshot = CreateSnapshot(true, DataClassification.Public, embeddingDims: 4, providerDims: 4, secretRef: $"env:{envVar}");
            var router = CreateRouter(snapshot, fakeHandler, new CountingLocalEmbeddingGenerator(4), globalDims: 4);
            var batchSvc = new BatchEmbeddingService(
                new CountingLocalEmbeddingGenerator(4),
                new FixedProfileProvider(4),
                Options.Create(new EmbeddingBatchOptions()),
                router);

            using var scope = IngestionAiContext.BeginScope("src-1", "prof-1");
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => batchSvc.EmbedAsync(["hello"], "prof-1"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task AuditPersistenceFailure_BeforeEgress_SendsZeroExternalRequests_AndFailsCall()
    {
        const string envVar = "HEMOU_TEST_AUDIT_FAIL_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-audit-fail");
        try
        {
            var fakeHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            var snapshot = CreateSnapshot(true, DataClassification.Public, 4, 4, $"env:{envVar}");
            var services = new ServiceCollection();
            services.AddSingleton<IDbConnectionFactory, ThrowingConnectionFactory>();
            services.AddScoped<ScopedIntegrationEventOutbox>();
            await using var provider = services.BuildServiceProvider();

            var router = CreateRouter(
                snapshot,
                fakeHandler,
                new CountingLocalEmbeddingGenerator(4),
                4,
                scopeFactory: provider.GetRequiredService<IServiceScopeFactory>());

            var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => gen.GenerateAsync(["hello"]));
            Assert.Contains("audit", ex.Message, StringComparison.OrdinalIgnoreCase);

            var chat = (await router.ResolveExtractionChatClientAsync("prof-1", "src-1"))!;
            await Assert.ThrowsAsync<InvalidOperationException>(() => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "x")]));
            Assert.Equal(0, fakeHandler.CallCount);

            // Denied decisions must also be durably recorded; persistence failure fails closed.
            var deniedRouter = CreateRouter(
                CreateSnapshot(false, DataClassification.Confidential, 1024, 1024, $"env:{envVar}"),
                fakeHandler,
                new CountingLocalEmbeddingGenerator(768),
                768,
                scopeFactory: provider.GetRequiredService<IServiceScopeFactory>());
            var deniedEx = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await deniedRouter.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
            Assert.Contains("audit", deniedEx.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, fakeHandler.CallCount);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task AuditPersistenceFailure_AfterEgress_PropagatesInsteadOfBeingSwallowed()
    {
        const string envVar = "HEMOU_TEST_POST_AUDIT_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-post-audit");
        try
        {
            var fakeHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { model = "embed-1", data = new[] { new { index = 0, embedding = new[] { 1f, 0f, 0f, 0f } } } }),
                    Encoding.UTF8,
                    "application/json")
            });
            var snapshot = CreateSnapshot(true, DataClassification.Public, 4, 4, $"env:{envVar}");
            var audits = new List<ExternalAiIngestionAuditedV1>();
            var router = new IngestionAiProviderRouter(
                new StaticSnapshotProvider(snapshot),
                new ExternalAiEgressPolicy(),
                new ExternalEndpointValidator(Options.Create(new ExternalAiOptions()), new TestHostEnvironment(Environments.Production)),
                new SecretReferenceResolver(Options.Create(new SecretOptions())),
                new SingleHttpClientFactory(new HttpClient(fakeHandler)),
                Options.Create(new AiProviderOptions { Provider = "Ollama", ChatProvider = "Ollama", Endpoint = "http://127.0.0.1:11434", EmbeddingDimensions = 4 }),
                Options.Create(new OcrOptions { Enabled = true }),
                new CountingLocalEmbeddingGenerator(4),
                auditObserver: a =>
                {
                    audits.Add(a);
                    if (a.Outcome == "Succeeded")
                        throw new InvalidOperationException("post-egress audit store unavailable");
                });

            var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            await Assert.ThrowsAsync<InvalidOperationException>(() => gen.GenerateAsync(["hello"]));
            Assert.Equal(1, fakeHandler.CallCount);
            Assert.Equal(["Allowed", "Succeeded"], audits.Select(a => a.Outcome));
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task PipelineCache_UnchangedConfigAcrossRefreshes_ReusesPipeline_ChangedOrRemovedConfigDisposesOld()
    {
        var pipelines = new HemouResiliencePipelines(Options.Create(new ResilienceOptions { RetryCount = 0, RequestTimeoutSeconds = 10 }));
        using var cache = new ExternalProviderPipelineCache();
        var provider = new AdminAiProviderDto("emb-1", "Embedding", "OpenAI", "https://api.example.com", "embed-1", null, "env:X", true, true, IsExternal: true, MaxRequestsPerMinute: 5);

        var first = cache.GetOrCreate(WithProviders(1, provider), provider, p => pipelines.CreateExternalProviderPipeline(p.MaxRequestsPerMinute));
        var second = cache.GetOrCreate(WithProviders(2, provider), provider, p => pipelines.CreateExternalProviderPipeline(p.MaxRequestsPerMinute));
        Assert.Same(first, second);

        var changed = provider with { MaxRequestsPerMinute = 10 };
        var third = cache.GetOrCreate(WithProviders(3, changed), changed, p => pipelines.CreateExternalProviderPipeline(p.MaxRequestsPerMinute));
        Assert.NotSame(first, third);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await first.RateLimiter!.AcquireAsync(1));

        var other = provider with { Id = "emb-2" };
        cache.GetOrCreate(WithProviders(4, other), other, p => pipelines.CreateExternalProviderPipeline(p.MaxRequestsPerMinute));
        Assert.Equal(1, cache.Count);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await third.RateLimiter!.AcquireAsync(1));
    }

    [Fact]
    public async Task RateLimitWindow_SurvivesSnapshotRefreshWithUnchangedProviderConfig()
    {
        const string envVar = "HEMOU_TEST_RPM_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-rpm-test");
        try
        {
            var fakeHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { model = "embed-1", data = new[] { new { index = 0, embedding = new[] { 1f, 0f, 0f, 0f } } } }),
                    Encoding.UTF8,
                    "application/json")
            });
            var baseSnapshot = CreateSnapshot(true, DataClassification.Public, 4, 4, $"env:{envVar}");
            var limited = baseSnapshot with
            {
                AiProviders = baseSnapshot.AiProviders!.Select(p => p with { MaxRequestsPerMinute = 1 }).ToArray()
            };
            var snapshots = new MutableSnapshotProvider(limited);
            var router = new IngestionAiProviderRouter(
                snapshots,
                new ExternalAiEgressPolicy(),
                new ExternalEndpointValidator(Options.Create(new ExternalAiOptions()), new TestHostEnvironment(Environments.Production)),
                new SecretReferenceResolver(Options.Create(new SecretOptions())),
                new SingleHttpClientFactory(new HttpClient(fakeHandler)),
                Options.Create(new AiProviderOptions { Provider = "Ollama", ChatProvider = "Ollama", Endpoint = "http://127.0.0.1:11434", EmbeddingDimensions = 4 }),
                Options.Create(new OcrOptions { Enabled = true }),
                new CountingLocalEmbeddingGenerator(4),
                resiliencePipelines: new HemouResiliencePipelines(Options.Create(new ResilienceOptions { RetryCount = 0, RequestTimeoutSeconds = 10 })));

            var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            await gen.GenerateAsync(["first"]);

            snapshots.Current = limited with { Version = limited.Version + 1 };
            var refreshed = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
            await Assert.ThrowsAsync<RateLimitRejectedException>(() => refreshed.GenerateAsync(["second"]));
            Assert.Equal(1, fakeHandler.CallCount);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Theory]
    [InlineData("http://127.0.0.1:11434", true)]
    [InlineData("http://localhost:11434", true)]
    [InlineData("http://[::1]:11434", true)]
    [InlineData("http://ollama:11434", true)]
    [InlineData("http://ocr:8884", true)]
    [InlineData("http://10.0.0.5:11434", false)]
    [InlineData("http://gpu-box.corp:11434", false)]
    [InlineData("https://api.openai.com", false)]
    [InlineData("http://user:pw@localhost:11434", false)]
    [InlineData("file:///etc/passwd", false)]
    public void TrustedLocalAiEndpoint_OnlyLoopbackOrConfiguredLocalHostsAreTrusted(string endpoint, bool expected) =>
        Assert.Equal(expected, TrustedLocalAiEndpoint.IsTrusted(endpoint, new ExternalAiOptions().TrustedLocalHosts));

    [Fact]
    public async Task UnboundStage_GlobalExternalEmbedding_DeniedForNonOptedInSource_WithZeroProviderCalls()
    {
        var snapshot = CreateUnboundSnapshot(allowEgress: false, DataClassification.Internal);
        var audits = new List<ExternalAiIngestionAuditedV1>();
        var globalEmbedder = new CountingLocalEmbeddingGenerator(4);
        var router = CreateRouter(snapshot, new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)), globalEmbedder, 4, audits, globalOptions: ExternalGlobalOptions());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
        Assert.Contains("source_egress_not_opted_in", ex.Message);
        Assert.Equal(0, globalEmbedder.CallCount);
        var denied = Assert.Single(audits);
        Assert.Equal(("Denied", "global:embedding", "OpenAI"), (denied.Outcome, denied.ProviderId, denied.ProviderKind));

        var globalChat = new CountingChatClient();
        var chatRouter = CreateRouter(snapshot, new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)), globalEmbedder, 4, audits, globalOptions: ExternalGlobalOptions(), globalChat: globalChat);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await chatRouter.ResolveExtractionChatClientAsync("prof-1", "src-1"));
        Assert.Equal(0, globalChat.CallCount);
        Assert.Contains(audits, a => a.Stage == "Extraction" && a.Outcome == "Denied");
    }

    [Fact]
    public async Task UnboundStage_GlobalExternalEmbedding_AllowedForOptedInSource_IsAudited()
    {
        var snapshot = CreateUnboundSnapshot(allowEgress: true, DataClassification.Public);
        var audits = new List<ExternalAiIngestionAuditedV1>();
        var globalEmbedder = new CountingLocalEmbeddingGenerator(4);
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { model = "text-embedding-3-small", data = new[] { new { index = 0, embedding = new[] { 1f, 0f, 0f, 0f } } } }),
                Encoding.UTF8,
                "application/json")
        });
        var router = CreateRouter(snapshot, handler, globalEmbedder, 4, audits, globalOptions: ExternalGlobalOptions());

        var gen = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
        Assert.NotSame(globalEmbedder, gen);
        await gen.GenerateAsync(["hello"]);

        Assert.Equal(0, globalEmbedder.CallCount);
        Assert.Equal("api.openai.example", Assert.Single(handler.Requests).RequestUri!.Host);
        Assert.Equal(["Allowed", "Succeeded"], audits.Select(a => a.Outcome));
    }

    [Fact]
    public async Task UnboundStage_AllowedGlobalExternalProvider_IsSubjectToEndpointValidatorAndGuardHandler()
    {
        var snapshot = CreateUnboundSnapshot(allowEgress: true, DataClassification.Public);
        snapshot = snapshot with { Sources = [snapshot.Sources[0] with { PiiRedactionBeforeExternal = false }] };
        var audits = new List<ExternalAiIngestionAuditedV1>();
        var globalEmbedder = new CountingLocalEmbeddingGenerator(4);
        var globalChat = new CountingChatClient();
        var redirect = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("http://169.254.169.254/") } });

        var privateIpOptions = new AiProviderOptions
        {
            Provider = "OpenAI", ChatProvider = "OpenAI", Endpoint = "https://10.0.0.5", ChatModel = "gpt-4o-mini", EmbeddingModel = "text-embedding-3-small", EmbeddingDimensions = 4
        };
        var blocked = CreateRouter(snapshot, redirect, globalEmbedder, 4, audits, globalOptions: privateIpOptions, globalChat: globalChat);
        var embEx = await Assert.ThrowsAsync<InvalidOperationException>(async () => await blocked.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
        var chatEx = await Assert.ThrowsAsync<InvalidOperationException>(async () => await blocked.ResolveExtractionChatClientAsync("prof-1", "src-1"));
        Assert.All(new[] { embEx, chatEx }, ex => Assert.Contains("invalid endpoint", ex.Message, StringComparison.Ordinal));
        Assert.Equal(2, audits.Count(a => a.Outcome == "Denied" && a.DenialReason == "external_endpoint_invalid"));

        var remoteOcrOptions = new OcrOptions { Enabled = true, Endpoint = "http://ocr.remote.example" };
        var blockedOcr = CreateRouter(snapshot, redirect, globalEmbedder, 4, audits, globalOcr: new HttpOcrService(new HttpClient(redirect), Options.Create(remoteOcrOptions)), ocrOptions: remoteOcrOptions);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await blockedOcr.ResolveOcrServiceAsync("prof-1", "src-1"));
        Assert.Equal(0, redirect.CallCount);

        var guardOptions = Options.Create(new ExternalAiOptions());
        var factory = new GuardedExternalHttpClientFactory(redirect, guardOptions);
        var httpsOcrOptions = new OcrOptions { Enabled = true, Endpoint = "https://ocr.remote.example" };
        var router = new IngestionAiProviderRouter(
            new StaticSnapshotProvider(snapshot),
            new ExternalAiEgressPolicy(),
            new ExternalEndpointValidator(guardOptions, new TestHostEnvironment(Environments.Production)),
            new SecretReferenceResolver(Options.Create(new SecretOptions())),
            factory,
            Options.Create(ExternalGlobalOptions()),
            Options.Create(httpsOcrOptions),
            globalEmbedder,
            globalChatClient: globalChat,
            globalOcrService: new HttpOcrService(new HttpClient(redirect), Options.Create(httpsOcrOptions)));

        var embedding = await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1");
        Assert.Contains("redirect", (await Assert.ThrowsAsync<HttpRequestException>(() => embedding.GenerateAsync(["pump"]))).Message, StringComparison.Ordinal);
        var chat = (await router.ResolveExtractionChatClientAsync("prof-1", "src-1"))!;
        Assert.Contains("redirect", (await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "x")]))).Message, StringComparison.Ordinal);
        var ocr = await router.ResolveOcrServiceAsync("prof-1", "src-1");
        var ocrResult = await ocr.RecognizeAsync(new MemoryStream([1]), new OcrRequest("a.png", "image/png", 1));
        Assert.Contains("redirect", ocrResult.ErrorMessage, StringComparison.Ordinal);

        Assert.Equal(3, redirect.CallCount);
        Assert.Equal([ExternalAiHttpClientFactory.ClientName, ExternalAiHttpClientFactory.ClientName, ExternalAiHttpClientFactory.ClientName], factory.Names);
        Assert.Equal(0, globalEmbedder.CallCount);
        Assert.Equal(0, globalChat.CallCount);
    }

    [Fact]
    public async Task MissingIngestionContext_GlobalExternalDenied_GlobalVerifiedLocalUnchanged()
    {
        var snapshot = CreateUnboundSnapshot(allowEgress: true, DataClassification.Public);
        var audits = new List<ExternalAiIngestionAuditedV1>();
        var globalEmbedder = new CountingLocalEmbeddingGenerator(4);
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        var externalRouter = CreateRouter(snapshot, handler, globalEmbedder, 4, audits, globalOptions: ExternalGlobalOptions(), withoutSnapshotProvider: true);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await externalRouter.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
        Assert.Contains("ingestion_context_missing", ex.Message);
        Assert.Equal(0, globalEmbedder.CallCount);

        var localRouter = CreateRouter(snapshot, handler, globalEmbedder, 4, audits, withoutSnapshotProvider: true);
        Assert.Same(globalEmbedder, await localRouter.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
        Assert.Same(globalEmbedder, await localRouter.ResolveEmbeddingGeneratorAsync(null, null));
    }

    [Fact]
    public async Task BoundExternalDenied_GlobalOllamaOnUntrustedHost_IsNotTreatedAsLocalFallback()
    {
        const string envVar = "HEMOU_TEST_UNTRUSTED_FALLBACK";
        Environment.SetEnvironmentVariable(envVar, "sk-untrusted-fallback");
        try
        {
            var snapshot = CreateSnapshot(false, DataClassification.Internal, 4, 4, $"env:{envVar}");
            var audits = new List<ExternalAiIngestionAuditedV1>();
            var globalEmbedder = new CountingLocalEmbeddingGenerator(4);
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            var remoteOllama = new AiProviderOptions { Provider = "Ollama", ChatProvider = "Ollama", Endpoint = "http://gpu-box.corp:11434", EmbeddingDimensions = 4 };
            var router = CreateRouter(snapshot, handler, globalEmbedder, 4, audits, globalOptions: remoteOllama);

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));
            Assert.Equal(0, handler.CallCount);
            Assert.Equal(0, globalEmbedder.CallCount);
            Assert.DoesNotContain(audits, a => a.Outcome == "FallbackLocal");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task UnboundOcr_GlobalRemoteHttpOcr_DeniedForNonOptedInSource()
    {
        var snapshot = CreateUnboundSnapshot(allowEgress: false, DataClassification.Internal);
        var audits = new List<ExternalAiIngestionAuditedV1>();
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var remoteOcrOptions = new OcrOptions { Enabled = true, Endpoint = "https://ocr.remote.example" };
        var globalOcr = new HttpOcrService(new HttpClient(handler), Options.Create(remoteOcrOptions));
        var router = CreateRouter(snapshot, handler, new CountingLocalEmbeddingGenerator(4), 4, audits, globalOcr: globalOcr, ocrOptions: remoteOcrOptions);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await router.ResolveOcrServiceAsync("prof-1", "src-1"));
        Assert.Equal(0, handler.CallCount);
        Assert.Contains(audits, a => a.Stage == "Ocr" && a.Outcome == "Denied");

        var localOcr = new HttpOcrService(new HttpClient(handler), Options.Create(new OcrOptions { Enabled = true }));
        var localRouter = CreateRouter(snapshot, handler, new CountingLocalEmbeddingGenerator(4), 4, audits, globalOcr: localOcr);
        Assert.Same(localOcr, await localRouter.ResolveOcrServiceAsync("prof-1", "src-1"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExternalEmbeddingAndExtraction_PiiRedactionBeforeExternal_RedactsEveryOutboundPayload(bool redact)
    {
        const string envVar = "HEMOU_TEST_PII_KEY";
        Environment.SetEnvironmentVariable(envVar, "sk-test-pii-provider");
        try
        {
            var fakeHandler = new RecordingHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    req.RequestUri!.AbsolutePath.EndsWith("/embeddings", StringComparison.Ordinal)
                        ? JsonSerializer.Serialize(new { model = "embed-1", data = new[] { new { index = 0, embedding = new[] { 1f, 0f, 0f, 0f } } } })
                        : JsonSerializer.Serialize(new { model = "gpt-4o-mini", choices = new[] { new { index = 0, message = new { role = "assistant", content = "ok" }, finish_reason = "stop" } } }),
                    Encoding.UTF8,
                    "application/json")
            });
            var baseSnapshot = CreateSnapshot(true, DataClassification.Internal, 4, 4, $"env:{envVar}");
            var snapshot = baseSnapshot with { Sources = [baseSnapshot.Sources[0] with { PiiRedactionBeforeExternal = redact }] };
            var router = CreateRouter(snapshot, fakeHandler, new CountingLocalEmbeddingGenerator(4), 4);
            const string text = "Pump P-101 owner alice@example.com phone +1 415 555 0100 key sk-live-abcdef123456";

            await (await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1")).GenerateAsync([text]);
            var chat = (await router.ResolveExtractionChatClientAsync("prof-1", "src-1"))!;
            await chat.GetResponseAsync([new ChatMessage(ChatRole.System, "Classify"), new ChatMessage(ChatRole.User, text)]);

            Assert.Equal(2, fakeHandler.Bodies.Count);
            foreach (var body in fakeHandler.Bodies)
            {
                Assert.Contains("P-101", body);
                Assert.Equal(!redact, body.Contains("alice@example.com", StringComparison.Ordinal));
                Assert.Equal(!redact, body.Contains("sk-live-abcdef123456", StringComparison.Ordinal));
                Assert.Equal(!redact, body.Contains("555 0100", StringComparison.Ordinal));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task ExternalOcr_WithPiiRedactionBeforeExternal_IsRefused_FallsBackOnlyToVerifiedLocalOcr()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var snapshot = new AdminConfigurationSnapshot(
            1,
            [new AdminSourceDto("src-1", "Document", ".", "prof-1", ["group:eng"], true, DateTimeOffset.UtcNow, true, DataClassification.Public, PiiRedactionBeforeExternal: true)],
            [],
            [],
            [],
            null,
            [new AdminAiProviderDto("ocr-ext", "Ocr", "ExternalOcrHttp", "https://ocr.example.com/v1/recognize", "ocr-v1", null, null, false, true, SupportsOcr: true, AuthScheme: "none", IsExternal: true)],
            [new AdminIndexProfileDto("prof-1", "embed", 4, "english", 400, 600, 50, OcrProviderId: "ocr-ext")]);
        var audits = new List<ExternalAiIngestionAuditedV1>();

        var noLocal = CreateRouter(snapshot, handler, new CountingLocalEmbeddingGenerator(4), 4, audits);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await noLocal.ResolveOcrServiceAsync("prof-1", "src-1"));
        Assert.Contains("pii_redaction_requires_local_ocr", ex.Message);
        Assert.Contains(audits, a => a.Outcome == "Denied" && a.DenialReason == "pii_redaction_requires_local_ocr");

        var localOcr = new HttpOcrService(new HttpClient(handler), Options.Create(new OcrOptions { Enabled = true }));
        var withLocal = CreateRouter(snapshot, handler, new CountingLocalEmbeddingGenerator(4), 4, audits, globalOcr: localOcr);
        Assert.Same(localOcr, await withLocal.ResolveOcrServiceAsync("prof-1", "src-1"));
        Assert.Contains(audits, a => a.Outcome == "FallbackLocal" && a.DenialReason == "pii_redaction_requires_local_ocr");
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task ExternalOllamaProvider_EmbeddingAndExtraction_UseSsrfProtectedNamedHttpClient()
    {
        var handler = new RecordingHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                req.RequestUri!.AbsolutePath == "/api/embed"
                    ? JsonSerializer.Serialize(new { model = "embed-1", embeddings = new[] { new[] { 1f, 0f, 0f, 0f } } })
                    : JsonSerializer.Serialize(new { model = "llama3", created_at = "2026-01-01T00:00:00Z", message = new { role = "assistant", content = "ok" }, done = true }),
                Encoding.UTF8,
                "application/json")
        });
        var factory = new NamedRecordingHttpClientFactory(handler);
        var baseSnapshot = CreateSnapshot(true, DataClassification.Public, 4, 4, "env:HEMOU_UNUSED", providerKind: "Ollama", authScheme: "none");
        var snapshot = baseSnapshot with { Sources = [baseSnapshot.Sources[0] with { PiiRedactionBeforeExternal = false }] };
        var router = new IngestionAiProviderRouter(
            new StaticSnapshotProvider(snapshot),
            new ExternalAiEgressPolicy(),
            new ExternalEndpointValidator(Options.Create(new ExternalAiOptions()), new TestHostEnvironment(Environments.Production)),
            new SecretReferenceResolver(Options.Create(new SecretOptions())),
            factory,
            Options.Create(new AiProviderOptions { Provider = "Ollama", Endpoint = "http://127.0.0.1:11434", EmbeddingDimensions = 4 }),
            Options.Create(new OcrOptions()),
            new CountingLocalEmbeddingGenerator(4));

        var embeddings = await (await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1")).GenerateAsync(["pump"]);
        var chat = (await router.ResolveExtractionChatClientAsync("prof-1", "src-1"))!;
        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Extract")]);

        Assert.Equal(4, embeddings[0].Vector.Length);
        Assert.Equal("ok", response.Text);
        Assert.Equal(2, handler.CallCount);
        Assert.All(handler.Requests, r => Assert.Equal("api.example.com", r.RequestUri!.Host));
        Assert.Equal([ExternalAiHttpClientFactory.ClientName, ExternalAiHttpClientFactory.ClientName], factory.Names);
    }

    [Fact]
    public async Task BoundOpenAiProvider_WithIsExternalFalse_ForNonOptedInSource_IsDeniedWithZeroCalls()
    {
        var fakeHandler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var snapshot = new AdminConfigurationSnapshot(
            1,
            [new AdminSourceDto("src-1", "Document", ".", "prof-1", ["group:eng"], true, DateTimeOffset.UtcNow, AllowExternalAiEgress: false, DataClassification.Internal, true)],
            [],
            [],
            [],
            null,
            [new AdminAiProviderDto("emb-1", "Embedding", "OpenAI", "https://api.openai.com", "embed-1", null, null, false, true, SupportsEmbeddings: true, AuthScheme: "none", IsExternal: false, EmbeddingDimensions: 4)],
            [new AdminIndexProfileDto("prof-1", "embed-1", 4, "english", 400, 600, 50, EmbeddingProviderId: "emb-1")]);

        var audits = new List<ExternalAiIngestionAuditedV1>();
        var localEmbedder = new CountingLocalEmbeddingGenerator(4);
        // Global dims differ (768 != 4) so fallback is not possible -> must fail closed (Denied) with 0 external calls.
        var router = CreateRouter(snapshot, fakeHandler, localEmbedder, globalDims: 768, audits: audits);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await router.ResolveEmbeddingGeneratorAsync("prof-1", "src-1"));

        Assert.Equal(0, fakeHandler.CallCount);
        Assert.Equal(0, localEmbedder.CallCount);
        Assert.Contains(audits, a => a.Outcome == "Denied" && a.DenialReason!.Contains("source_egress_not_opted_in", StringComparison.Ordinal));
    }

    private static AdminConfigurationSnapshot CreateUnboundSnapshot(bool allowEgress, DataClassification classification) =>
        new(
            1,
            [new AdminSourceDto("src-1", "Document", ".", "prof-1", ["group:eng"], true, DateTimeOffset.UtcNow, allowEgress, classification, true)],
            [],
            [],
            [],
            null,
            [],
            [new AdminIndexProfileDto("prof-1", "embed-1", 4, "english", 400, 600, 50)]);

    private static AiProviderOptions ExternalGlobalOptions() => new()
    {
        Provider = "OpenAI",
        ChatProvider = "OpenAI",
        Endpoint = "https://api.openai.example",
        ChatModel = "gpt-4o-mini",
        EmbeddingModel = "text-embedding-3-small",
        EmbeddingDimensions = 4
    };

    private static AdminConfigurationSnapshot WithProviders(long version, params AdminAiProviderDto[] providers) =>
        new(version, [], [], [], [], null, providers, []);

    private static AdminConfigurationSnapshot CreateSnapshot(
        bool allowEgress,
        DataClassification classification,
        int embeddingDims,
        int providerDims,
        string secretRef,
        string providerKind = "OpenAI",
        string authScheme = "bearer",
        string? authHeaderName = null) =>
        new(
            1,
            [new AdminSourceDto("src-1", "Document", ".", "prof-1", ["group:eng"], true, DateTimeOffset.UtcNow, allowEgress, classification, true)],
            [],
            [],
            [],
            null,
            [
                new AdminAiProviderDto("emb-1", "Embedding", providerKind, "https://api.example.com", "embed-1", "embed-1", secretRef, true, true, SupportsEmbeddings: true, AuthScheme: authScheme, AuthHeaderName: authHeaderName, IsExternal: true, EmbeddingDimensions: providerDims),
                new AdminAiProviderDto("ext-1", "Extraction", providerKind, "https://api.example.com", "gpt-4o-mini", "gpt-4o-mini", secretRef, true, true, SupportsExtraction: true, AuthScheme: authScheme, AuthHeaderName: authHeaderName, IsExternal: true)
            ],
            [new AdminIndexProfileDto("prof-1", "embed-1", embeddingDims, "english", 400, 600, 50, EmbeddingProviderId: "emb-1", ExtractionProviderId: "ext-1")]);

    private static IngestionAiProviderRouter CreateRouter(
        AdminConfigurationSnapshot snapshot,
        HttpMessageHandler handler,
        IEmbeddingGenerator<string, Embedding<float>> localEmbedder,
        int globalDims,
        List<ExternalAiIngestionAuditedV1>? audits = null,
        HemouResiliencePipelines? pipelines = null,
        IServiceScopeFactory? scopeFactory = null,
        AiProviderOptions? globalOptions = null,
        IOcrService? globalOcr = null,
        OcrOptions? ocrOptions = null,
        bool withoutSnapshotProvider = false,
        IChatClient? globalChat = null)
    {
        return new IngestionAiProviderRouter(
            withoutSnapshotProvider ? null : new StaticSnapshotProvider(snapshot),
            new ExternalAiEgressPolicy(),
            new ExternalEndpointValidator(Options.Create(new ExternalAiOptions()), new TestHostEnvironment(Environments.Production)),
            new SecretReferenceResolver(Options.Create(new SecretOptions())),
            new SingleHttpClientFactory(new HttpClient(handler)),
            Options.Create(globalOptions ?? new AiProviderOptions
            {
                Provider = "Ollama",
                ChatProvider = "Ollama",
                Endpoint = "http://127.0.0.1:11434",
                EmbeddingDimensions = globalDims,
                RequestTimeoutSeconds = 30
            }),
            Options.Create(ocrOptions ?? new OcrOptions { Enabled = true }),
            localEmbedder,
            globalChatClient: globalChat,
            globalOcrService: globalOcr,
            resiliencePipelines: pipelines,
            scopeFactory: scopeFactory,
            auditObserver: audits is null ? null : a => audits.Add(a));
    }

    private sealed class NamedRecordingHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public List<string> Names { get; } = [];

        public HttpClient CreateClient(string name)
        {
            Names.Add(name);
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private sealed class GuardedExternalHttpClientFactory(HttpMessageHandler inner, IOptions<ExternalAiOptions> options) : IHttpClientFactory
    {
        public List<string> Names { get; } = [];

        public HttpClient CreateClient(string name)
        {
            Names.Add(name);
            return name == ExternalAiHttpClientFactory.ClientName
                ? new HttpClient(new ExternalAiGuardHandler(options) { InnerHandler = inner })
                : new HttpClient(inner, disposeHandler: false);
        }
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            Requests.Add(request);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return responder(request);
        }
    }

    private sealed class ThrowingConnectionFactory : IDbConnectionFactory
    {
        public Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("audit database unavailable");
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class MutableSnapshotProvider(AdminConfigurationSnapshot initial) : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current { get; set; } = initial;
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StaticSnapshotProvider(AdminConfigurationSnapshot snapshot) : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current => snapshot;
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class CountingLocalEmbeddingGenerator(int dims) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int CallCount { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            var res = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var _ in values)
            {
                var vec = new float[dims];
                vec[0] = 1f;
                res.Add(new Embedding<float>(vec));
            }
            return Task.FromResult(res);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CountingChatClient : IChatClient
    {
        public int CallCount { get; private set; }
        public List<string> ReceivedTexts { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            ReceivedTexts.AddRange(messages.Select(m => m.Text));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FixedProfileProvider(int dims) : IIndexProfileProvider
    {
        public IndexProfileDescriptor Get(string profileName) =>
            new(profileName, "embed-1", dims, "english", 400, 600, 50);

        public IReadOnlyList<IndexProfileDescriptor> List() => [Get("prof-1")];
    }

    private sealed class TestHostEnvironment(string envName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "Hemou.Infrastructure.Tests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
