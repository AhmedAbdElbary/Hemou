using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Hemou.Api;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Security;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Security.Tests;

public sealed class ExternalAiSecurityTests
{
    [Theory]
    [InlineData("https://0.0.0.0/v1/embeddings")]
    [InlineData("https://127.0.0.1/v1/embeddings")]
    [InlineData("https://10.0.0.1/v1/embeddings")]
    [InlineData("https://172.16.0.1/v1/embeddings")]
    [InlineData("https://172.31.255.254/v1/embeddings")]
    [InlineData("https://192.168.1.1/v1/embeddings")]
    [InlineData("https://169.254.169.254/latest/meta-data/")]
    [InlineData("https://100.64.0.1/v1/embeddings")]
    [InlineData("https://100.127.255.254/v1/embeddings")]
    [InlineData("https://224.0.0.1/v1/embeddings")]
    [InlineData("https://240.0.0.1/v1/embeddings")]
    [InlineData("https://255.255.255.255/v1/embeddings")]
    [InlineData("https://[::]/v1/embeddings")]
    [InlineData("https://[::1]/v1/embeddings")]
    [InlineData("https://[fc00::1]/v1/embeddings")]
    [InlineData("https://[fd12:3456::1]/v1/embeddings")]
    [InlineData("https://[fe80::1]/v1/embeddings")]
    [InlineData("https://[ff02::1]/v1/embeddings")]
    [InlineData("https://[::ffff:169.254.169.254]/latest/meta-data/")]
    [InlineData("https://[::ffff:127.0.0.1]/v1/embeddings")]
    [InlineData("https://[::127.0.0.1]/v1/embeddings")]
    [InlineData("https://user:pass@api.openai.com/v1/embeddings")]
    [InlineData("https://api.openai.com/v1/embeddings#frag")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://api.openai.com/v1/embeddings")]
    [InlineData("http://api.openai.com/v1/embeddings")]
    [InlineData("http://127.0.0.1:8080/v1/embeddings")]
    [InlineData("https://localhost/v1/embeddings")]
    public void ExternalEndpointValidator_Production_BlocksSsrfAndInsecureEndpoints(string endpoint)
    {
        var validator = new ExternalEndpointValidator(
            Options.Create(new ExternalAiOptions { AllowInsecureLoopbackForDevelopment = true }),
            new TestHostEnvironment(Environments.Production));

        var ok = validator.TryValidate(endpoint, out _, out var error);
        Assert.False(ok, $"Expected endpoint '{endpoint}' to be blocked in Production.");
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void ExternalEndpointValidator_AllowedHosts_EnforcesAllowlist()
    {
        var validator = new ExternalEndpointValidator(
            Options.Create(new ExternalAiOptions { AllowedHosts = ["api.openai.com"] }),
            new TestHostEnvironment(Environments.Production));

        Assert.True(validator.TryValidate("https://api.openai.com/v1/embeddings", out _, out _));
        Assert.False(validator.TryValidate("https://evil.example.com/v1/embeddings", out _, out _));
    }

    [Fact]
    public async Task ExternalHttpClient_ConnectCallback_BlocksDnsRebindingToPrivateIp()
    {
        var validator = new ExternalEndpointValidator(
            Options.Create(new ExternalAiOptions()),
            new TestHostEnvironment(Environments.Production));

        using var primary = ExternalAiHttpClientFactory.CreatePrimaryHandler(
            validator,
            Options.Create(new ExternalAiOptions()),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("169.254.169.254") }));

        using var client = new HttpClient(primary);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetAsync("https://rebind.example.com/v1/embeddings"));

        Assert.Contains("blocked IP", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExternalHttpClient_RedirectToMetadata_IsNotFollowedAndThrows()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.MapPost("/v1/embeddings", () => Results.Redirect("http://169.254.169.254/latest/meta-data/", permanent: false));
        await app.StartAsync();

        try
        {
            var baseUrl = app.Urls.Single();
            var opts = Options.Create(new ExternalAiOptions { AllowInsecureLoopbackForDevelopment = true });
            var validator = new ExternalEndpointValidator(opts, new TestHostEnvironment(Environments.Development));
            using var primary = ExternalAiHttpClientFactory.CreatePrimaryHandler(validator, opts);
            using var guard = new ExternalAiGuardHandler(opts) { InnerHandler = primary };
            using var client = new HttpClient(guard);

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/embeddings?api-key=secret123")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };

            var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(req));
            Assert.Contains("redirect", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret123", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public void SecretReferenceResolver_RejectsTraversalAndMissingSecrets_AndRedactsValue()
    {
        var secretsDir = Path.Combine(Path.GetTempPath(), $"hemou-sec-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(secretsDir);
        try
        {
            var resolver = new SecretReferenceResolver(Options.Create(new SecretOptions { Directory = secretsDir }));

            // Missing env var fails closed without leaking value
            var missingEx = Assert.Throws<SecretResolutionException>(() => resolver.Resolve("env:HEMOU_DOES_NOT_EXIST_999"));
            Assert.Contains("env", missingEx.Message);
            Assert.Contains("HEMOU_DOES_NOT_EXIST_999", missingEx.Message);

            // Unknown scheme fails closed
            Assert.Throws<SecretResolutionException>(() => resolver.Resolve("vault:secret/foo"));

            // Traversal / rooted file refs rejected
            Assert.Throws<SecretResolutionException>(() => resolver.Resolve("file:../x"));
            Assert.Throws<SecretResolutionException>(() => resolver.Resolve("file:/etc/passwd"));
            Assert.Throws<SecretResolutionException>(() => resolver.Resolve("file:sub\\key"));

            // Valid file secret wrapped in RedactedSecret
            var secretFile = Path.Combine(secretsDir, "openai_key");
            File.WriteAllText(secretFile, "sk-FILE-SECRET-12345\n");
            var resolved = resolver.Resolve("file:openai_key");
            Assert.Equal("***", resolved.ToString());
            Assert.Equal("sk-FILE-SECRET-12345", resolved.Reveal());
        }
        finally
        {
            Directory.Delete(secretsDir, recursive: true);
        }
    }

    [Fact]
    public async Task SentinelApiKey_NeverLeaksAcrossLogsActivitiesExceptionsOutboxOrDtos()
    {
        const string sentinel = "sk-SENTINEL-9f3b2c";
        const string envVar = "HEMOU_TEST_SENTINEL";
        Environment.SetEnvironmentVariable(envVar, sentinel);

        try
        {
            var logProvider = new CapturingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(b => b.AddProvider(logProvider).SetMinimumLevel(LogLevel.Trace));
            var logScrubber = new SensitiveLogScrubbingProcessor();
            var activityScrubber = new SensitiveDataScrubbingProcessor();

            using var activitySource = new ActivitySource("Hemou.Security.Tests");
            var capturedActivities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => ReferenceEquals(source, activitySource),
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity =>
                {
                    activityScrubber.OnEnd(activity);
                    capturedActivities.Add(activity);
                }
            };
            ActivitySource.AddActivityListener(listener);

            using (var activity = activitySource.StartActivity("external-ai-call"))
            {
                activity?.SetTag("http.request.header.authorization", $"Bearer {sentinel}");
                activity?.SetTag("http.request.header.api-key", sentinel);
                activity?.AddEvent(new ActivityEvent("outbound", tags: new ActivityTagsCollection
                {
                    { "x-api-key", sentinel },
                    { "url", $"https://api.openai.com/v1/embeddings?api-key={sentinel}" }
                }));
            }

            var capturedActivity = Assert.Single(capturedActivities);
            foreach (var tag in capturedActivity.TagObjects)
                Assert.DoesNotContain(sentinel, tag.Value?.ToString() ?? string.Empty, StringComparison.Ordinal);
            foreach (var evt in capturedActivity.Events)
                foreach (var tag in evt.Tags)
                    Assert.DoesNotContain(sentinel, tag.Value?.ToString() ?? string.Empty, StringComparison.Ordinal);

            // Simulate failing external HTTP call with sentinel in request header & query
            var handler = new EchoFailHandler();
            var httpFactory = new SingleHttpClientFactory(new HttpClient(handler));
            var snapshot = new AdminConfigurationSnapshot(
                1,
                [new AdminSourceDto("pub-src", "Document", ".", "p1", ["group:eng"], true, DateTimeOffset.UtcNow, true, DataClassification.Public, true)],
                [],
                [],
                [],
                null,
                [new AdminAiProviderDto("ext-1", "Embedding", "OpenAI", "https://api.openai.com", "text-embedding-3-small", null, $"env:{envVar}", true, true, SupportsEmbeddings: true, AuthScheme: "bearer", IsExternal: true, EmbeddingDimensions: 4)],
                [new AdminIndexProfileDto("p1", "text-embedding-3-small", 4, "english", 400, 600, 50, EmbeddingProviderId: "ext-1")]);

            var audits = new List<ExternalAiIngestionAuditedV1>();
            var router = new IngestionAiProviderRouter(
                new StaticSnapshotProvider(snapshot),
                new ExternalAiEgressPolicy(),
                new ExternalEndpointValidator(Options.Create(new ExternalAiOptions()), new TestHostEnvironment(Environments.Production)),
                new SecretReferenceResolver(Options.Create(new SecretOptions())),
                httpFactory,
                Options.Create(new AiProviderOptions { Provider = "Ollama", Endpoint = "http://127.0.0.1:11434", EmbeddingDimensions = 1024 }),
                Options.Create(new OcrOptions()),
                new DummyEmbeddingGenerator(),
                logger: loggerFactory.CreateLogger<IngestionAiProviderRouter>(),
                auditObserver: a => audits.Add(a));

            var gen = await router.ResolveEmbeddingGeneratorAsync("p1", "pub-src", Guid.NewGuid());
            var ex = await Assert.ThrowsAsync<HttpRequestException>(() => gen.GenerateAsync(["hello"]));
            for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
                Assert.DoesNotContain(sentinel, cur.Message, StringComparison.Ordinal);

            // Outbox payloads
            var auditJson = JsonSerializer.Serialize(audits);
            Assert.DoesNotContain(sentinel, auditJson, StringComparison.Ordinal);

            var adminAudit = new AdminChangeAuditedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "t1", "admin", "AdminAiProviderUpserted", "ai-provider:ext-1", true, 0);
            Assert.DoesNotContain(sentinel, JsonSerializer.Serialize(adminAudit), StringComparison.Ordinal);

            // DTO JSON
            var dtoJson = JsonSerializer.Serialize(snapshot.AiProviders);
            Assert.DoesNotContain(sentinel, dtoJson, StringComparison.Ordinal);

            // Scrubbed log strings via real OTel LogRecord pipeline
            var capturedLogs = new List<string>();
            using var otelLoggerFactory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
            {
                o.IncludeFormattedMessage = true;
                o.AddProcessor(logScrubber);
                o.AddProcessor(new OpenTelemetry.SimpleLogRecordExportProcessor(new CapturingLogExporter(capturedLogs)));
            }));
            var otelLogger = otelLoggerFactory.CreateLogger("ExternalAiTest");
            otelLogger.LogError("Failed request Authorization: Bearer {Token} url=https://api.openai.com/v1?api-key={Key}", sentinel, sentinel);
            otelLoggerFactory.Dispose();

            Assert.NotEmpty(capturedLogs);
            foreach (var msg in capturedLogs)
                Assert.DoesNotContain(sentinel, msg, StringComparison.Ordinal);

            foreach (var entry in logProvider.Entries)
                Assert.DoesNotContain(sentinel, entry, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public void ExternalEgressPiiRedactor_IsAlwaysActive_AndRedactsBuiltInCategoriesWithoutAuditPatterns()
    {
        var redactor = new ExternalEgressPiiRedactor();
        const string jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";
        var input = string.Join(" | ",
            "mail alice.smith@contoso.com",
            "call +44 20 7946 0958 or (415) 555-0100 or 415-555-0199",
            "ssn 123-45-6789",
            "passport no X1234567",
            "card 4111 1111 1111 1111",
            "key sk-proj-AbCdEf0123456789",
            "github ghp_0123456789abcdefABCDEF0123456789",
            "aws AKIAIOSFODNN7EXAMPLE",
            "Authorization: Bearer abc.def-ghi_jkl0123",
            $"jwt {jwt}",
            "password=Hunter2Secret",
            "host 10.20.30.40 and fe80::1ff:fe23:4567:890a",
            "Pump P-101 rev 3 at 12:30:45 drawing DWG-2024-0042 order 1234567890123");

        var output = redactor.Redact(input);

        foreach (var secret in new[]
        {
            "alice.smith@contoso.com", "7946 0958", "555-0100", "555-0199", "123-45-6789", "X1234567",
            "4111 1111 1111 1111", "sk-proj-AbCdEf0123456789", "ghp_0123456789abcdefABCDEF0123456789",
            "AKIAIOSFODNN7EXAMPLE", "abc.def-ghi_jkl0123", jwt, "Hunter2Secret", "10.20.30.40", "fe80::1ff:fe23:4567:890a"
        })
        {
            Assert.DoesNotContain(secret, output, StringComparison.Ordinal);
        }

        Assert.Contains("Pump P-101 rev 3 at 12:30:45 drawing DWG-2024-0042 order 1234567890123", output, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:EMAIL]", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ExternalEgressPiiRedactor_AppliesConfiguredPatternsInAddition()
    {
        var redactor = new ExternalEgressPiiRedactor([@"EMP-\d{6}"]);

        var output = redactor.Redact("Inspector EMP-123456 signed off alice@contoso.com");

        Assert.Equal("Inspector [REDACTED] signed off [REDACTED:EMAIL]", output);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task UpstreamErrorEchoingCustomKey_NeverAppearsInExceptionsOrLogs(HttpStatusCode status)
    {
        const string customKey = "CUSTOM-KEY-7d1e9a";
        const string envVar = "HEMOU_TEST_CUSTOM_KEY";
        Environment.SetEnvironmentVariable(envVar, customKey);
        try
        {
            var echoBody = JsonSerializer.Serialize(new { error = new { message = $"Invalid key {customKey}", code = customKey, type = "invalid_request_error" } });
            var handler = new StubHandler(_ => new HttpResponseMessage(status) { Content = new StringContent(echoBody, Encoding.UTF8, "application/json") });
            var logProvider = new CapturingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(b => b.AddProvider(logProvider).SetMinimumLevel(LogLevel.Trace));
            var router = CreateCustomKeyRouter(handler, $"env:{envVar}", loggerFactory.CreateLogger<IngestionAiProviderRouter>());

            var embedding = await router.ResolveEmbeddingGeneratorAsync("p1", "pub-src", Guid.NewGuid());
            var embEx = await Assert.ThrowsAsync<HttpRequestException>(() => embedding.GenerateAsync(["hello"]));
            var chat = (await router.ResolveExtractionChatClientAsync("p1", "pub-src", Guid.NewGuid()))!;
            var chatEx = await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));
            var ocr = new ExternalHttpOcrService(
                new HttpClient(handler),
                new AdminAiProviderDto("ocr-1", "Ocr", "ExternalOcrHttp", "https://ocr.example.com/recognize", "ocr", null, $"env:{envVar}", false, true, SupportsOcr: true, AuthScheme: "custom-header", AuthHeaderName: "X-Api-Key", IsExternal: true),
                new SecretReferenceResolver(Options.Create(new SecretOptions())),
                Options.Create(new OcrOptions { Enabled = true }));
            var ocrEx = await Assert.ThrowsAsync<HttpRequestException>(() => ocr.RecognizeAsync(new MemoryStream([1, 2, 3]), new OcrRequest("a.png", "image/png", 1)));

            foreach (var ex in new Exception[] { embEx, chatEx, ocrEx })
            {
                Assert.Equal(status, ((HttpRequestException)ex).StatusCode);
                Assert.Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(customKey, ex.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain("Invalid key", ex.ToString(), StringComparison.Ordinal);
            }

            foreach (var entry in logProvider.Entries)
                Assert.DoesNotContain(customKey, entry, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public void UpstreamErrorSanitizer_KeepsOnlySafeErrorCodes()
    {
        Assert.Equal("invalid_api_key", UpstreamErrorSanitizer.TryGetSafeErrorCode("{\"error\":{\"code\":\"invalid_api_key\"}}", "sk-abcdef123456"));
        Assert.Equal("rate_limit_exceeded", UpstreamErrorSanitizer.TryGetSafeErrorCode("{\"error\":{\"code\":null,\"type\":\"rate_limit_exceeded\"}}", null));
        Assert.Null(UpstreamErrorSanitizer.TryGetSafeErrorCode("{\"error\":{\"code\":\"Bearer abc def\"}}", null));
        Assert.Null(UpstreamErrorSanitizer.TryGetSafeErrorCode("not json sk-123", null));
    }

    [Fact]
    public async Task ChunkedOversizedResponses_WithoutContentLength_FailBounded()
    {
        const string envVar = "HEMOU_TEST_BOUNDED_KEY";
        Environment.SetEnvironmentVariable(envVar, "bounded-key");
        try
        {
            var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnknownLengthContent(64 * 1024) });
            var client = new HttpClient(handler) { MaxResponseContentBufferSize = 1024 };
            var router = CreateCustomKeyRouter(handler, $"env:{envVar}", null, client);

            var embedding = await router.ResolveEmbeddingGeneratorAsync("p1", "pub-src", Guid.NewGuid());
            var embEx = await Assert.ThrowsAsync<InvalidOperationException>(() => embedding.GenerateAsync(["hello"]));
            var chat = (await router.ResolveExtractionChatClientAsync("p1", "pub-src", Guid.NewGuid()))!;
            var chatEx = await Assert.ThrowsAsync<InvalidOperationException>(() => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));
            var streamEx = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await foreach (var _ in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
                {
                }
            });
            var ocr = new ExternalHttpOcrService(
                client,
                new AdminAiProviderDto("ocr-1", "Ocr", "ExternalOcrHttp", "https://ocr.example.com/recognize", "ocr", null, null, false, true, SupportsOcr: true, AuthScheme: "none", IsExternal: true),
                new SecretReferenceResolver(Options.Create(new SecretOptions())),
                Options.Create(new OcrOptions { Enabled = true }));
            var ocrEx = await Assert.ThrowsAsync<InvalidOperationException>(() => ocr.RecognizeAsync(new MemoryStream([1]), new OcrRequest("a.png", "image/png", 1)));

            foreach (var ex in new[] { embEx, chatEx, streamEx, ocrEx })
                Assert.Contains("1024 bytes", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task ExternalOllama_Http400EchoingSecret_NeverLeaksRawBodyIntoExceptionsOrLogs()
    {
        const string secret = "OLLAMA-SECRET-5c2b8e";
        const string envVar = "HEMOU_TEST_OLLAMA_KEY";
        Environment.SetEnvironmentVariable(envVar, secret);
        try
        {
            var echoBody = JsonSerializer.Serialize(new { error = $"raw upstream failure for key {secret}" });
            var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(echoBody, Encoding.UTF8, "application/json") });
            var logProvider = new CapturingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(b => b.AddProvider(logProvider).SetMinimumLevel(LogLevel.Trace));
            var router = CreateCustomKeyRouter(handler, $"env:{envVar}", loggerFactory.CreateLogger<IngestionAiProviderRouter>(), providerKind: "Ollama", clientFactory: () => new HttpClient(handler, disposeHandler: false));

            var embedding = await router.ResolveEmbeddingGeneratorAsync("p1", "pub-src", Guid.NewGuid());
            var embEx = await Assert.ThrowsAsync<HttpRequestException>(() => embedding.GenerateAsync(["hello"]));
            var chat = (await router.ResolveExtractionChatClientAsync("p1", "pub-src", Guid.NewGuid()))!;
            var chatEx = await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));
            var streamEx = await Assert.ThrowsAsync<HttpRequestException>(async () =>
            {
                await foreach (var _ in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
                {
                }
            });

            foreach (var ex in new[] { embEx, chatEx, streamEx })
            {
                Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
                Assert.Contains("400", ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, ex.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain("raw upstream failure", ex.ToString(), StringComparison.Ordinal);
            }

            foreach (var entry in logProvider.Entries)
            {
                Assert.DoesNotContain(secret, entry, StringComparison.Ordinal);
                Assert.DoesNotContain("raw upstream failure", entry, StringComparison.Ordinal);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ExternalOllama_NonSuccessWithSecretInReasonPhrase_NeverLeaksIntoException(HttpStatusCode status)
    {
        const string secret = "OLLAMA-REASON-SECRET-9f4a1d";
        const string envVar = "HEMOU_TEST_OLLAMA_REASON_KEY";
        Environment.SetEnvironmentVariable(envVar, secret);
        try
        {
            var handler = new StubHandler(_ => new HttpResponseMessage(status)
            {
                ReasonPhrase = $"denied for key {secret}",
                Content = new StringContent($"raw body {secret}", Encoding.UTF8, "text/plain"),
            });
            var router = CreateCustomKeyRouter(handler, $"env:{envVar}", null, providerKind: "Ollama", clientFactory: () => new HttpClient(handler, disposeHandler: false));

            var embedding = await router.ResolveEmbeddingGeneratorAsync("p1", "pub-src", Guid.NewGuid());
            var embEx = await Assert.ThrowsAsync<HttpRequestException>(() => embedding.GenerateAsync(["hello"]));
            var chat = (await router.ResolveExtractionChatClientAsync("p1", "pub-src", Guid.NewGuid()))!;
            var chatEx = await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));
            var streamEx = await Assert.ThrowsAsync<HttpRequestException>(async () =>
            {
                await foreach (var _ in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
                {
                }
            });

            foreach (var ex in new[] { embEx, chatEx, streamEx })
            {
                Assert.Equal(status, ex.StatusCode);
                Assert.Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
                Assert.Null(ex.InnerException);
                Assert.DoesNotContain(secret, ex.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain("denied for key", ex.ToString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task ExternalOllama_ChunkedOversizedResponse_IsBoundedByGuardHandler()
    {
        const string envVar = "HEMOU_TEST_OLLAMA_BOUNDED_KEY";
        Environment.SetEnvironmentVariable(envVar, "bounded-key");
        try
        {
            var stub = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnknownLengthContent(64 * 1024) });
            var guard = new ExternalAiGuardHandler(Options.Create(new ExternalAiOptions { MaxResponseBytes = 1024 })) { InnerHandler = stub };
            var router = CreateCustomKeyRouter(stub, $"env:{envVar}", null, providerKind: "Ollama", clientFactory: () => new HttpClient(guard, disposeHandler: false));

            var embedding = await router.ResolveEmbeddingGeneratorAsync("p1", "pub-src", Guid.NewGuid());
            var embEx = await Assert.ThrowsAnyAsync<Exception>(() => embedding.GenerateAsync(["hello"]));
            var chat = (await router.ResolveExtractionChatClientAsync("p1", "pub-src", Guid.NewGuid()))!;
            var streamEx = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await foreach (var _ in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
                {
                }
            });

            foreach (var ex in new[] { embEx, streamEx })
                Assert.Contains("maximum allowed size (1024 bytes)", ex.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public async Task BoundedResponseReader_ErrorPrefix_RespectsSmallerMaxResponseBytes()
    {
        var prefix = await BoundedResponseReader.ReadErrorPrefixAsync(new UnknownLengthContent(64 * 1024), 1024, CancellationToken.None);
        var defaultPrefix = await BoundedResponseReader.ReadErrorPrefixAsync(new UnknownLengthContent(128 * 1024), 0, CancellationToken.None);

        Assert.Equal(1024, prefix.Length);
        Assert.Equal(BoundedResponseReader.MaxErrorBodyBytes, defaultPrefix.Length);
    }
    private static IngestionAiProviderRouter CreateCustomKeyRouter(
        HttpMessageHandler handler,
        string secretRef,
        ILogger<IngestionAiProviderRouter>? logger,
        HttpClient? client = null,
        string providerKind = "OpenAICompatible",
        Func<HttpClient>? clientFactory = null)
    {
        var snapshot = new AdminConfigurationSnapshot(
            1,
            [new AdminSourceDto("pub-src", "Document", ".", "p1", ["group:eng"], true, DateTimeOffset.UtcNow, true, DataClassification.Public, false)],
            [],
            [],
            [],
            null,
            [new AdminAiProviderDto("ext-1", "Embedding", providerKind, "https://api.example.com", "m1", null, secretRef, true, true, SupportsEmbeddings: true, SupportsExtraction: true, AuthScheme: "custom-header", AuthHeaderName: "X-Api-Key", IsExternal: true, EmbeddingDimensions: 4)],
            [new AdminIndexProfileDto("p1", "m1", 4, "english", 400, 600, 50, EmbeddingProviderId: "ext-1", ExtractionProviderId: "ext-1")]);

        return new IngestionAiProviderRouter(
            new StaticSnapshotProvider(snapshot),
            new ExternalAiEgressPolicy(),
            new ExternalEndpointValidator(Options.Create(new ExternalAiOptions()), new TestHostEnvironment(Environments.Production)),
            new SecretReferenceResolver(Options.Create(new SecretOptions())),
            clientFactory is null ? new SingleHttpClientFactory(client ?? new HttpClient(handler)) : new PerCallHttpClientFactory(clientFactory),
            Options.Create(new AiProviderOptions { Provider = "Ollama", Endpoint = "http://127.0.0.1:11434", EmbeddingDimensions = 4 }),
            Options.Create(new OcrOptions()),
            new DummyEmbeddingGenerator(),
            logger: logger);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class UnknownLengthContent(int totalBytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var chunk = Encoding.ASCII.GetBytes(new string('a', 512));
            for (var written = 0; written < totalBytes; written += chunk.Length)
                await stream.WriteAsync(chunk);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }

    private sealed class TestHostEnvironment(string envName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "Hemou.Security.Tests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class EchoFailHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"error\":\"invalid_api_key\"}", Encoding.UTF8, "application/json")
            };
            return Task.FromResult(resp);
        }
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class PerCallHttpClientFactory(Func<HttpClient> create) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => create();
    }

    private sealed class StaticSnapshotProvider(AdminConfigurationSnapshot snapshot) : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current => snapshot;
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class DummyEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>());

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CapturingLogExporter(List<string> sink) : OpenTelemetry.BaseExporter<OpenTelemetry.Logs.LogRecord>
    {
        public override OpenTelemetry.ExportResult Export(in OpenTelemetry.Batch<OpenTelemetry.Logs.LogRecord> batch)
        {
            foreach (var record in batch)
                sink.Add(record.FormattedMessage ?? record.Body ?? string.Empty);
            return OpenTelemetry.ExportResult.Success;
        }
    }
}
