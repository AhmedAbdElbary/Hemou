using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Parsing;
using Hemou.CorpusGenerator;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.SharedKernel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace Hemou.Infrastructure.Tests;

public sealed class MetadataExtractionTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"hemou-bench-{Guid.NewGuid():N}");

    [Fact]
    public async Task MetadataAccuracyBenchmark_AchievesAtLeast95PercentPerFieldAcrossBothTemplates()
    {
        var manifest = new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions
        {
            OutputPath = _tempDir,
            Seed = 42
        });

        var appSettingsPath = LocateApiAppSettings();
        var config = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouKnowledgeFormats(config);
        services.AddHemouKnowledgeParsing(config);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeExtraction(config);

        await using var provider = services.BuildServiceProvider();
        var parser = provider.GetServices<IDocumentParser>().First(p => p.Name == "PdfPig");
        var extractor = provider.GetRequiredService<IMetadataExtractor>();

        var benchmark = new MetadataAccuracyBenchmark(parser, extractor);
        var entries = manifest.Files
            .Where(f => f.ExpectedDocumentType is "Drawing" or "TechnicalSpecification" or "Certificate")
            .Select(f => (f.RelativePath, f.ExpectedDocumentType, f.Metadata))
            .ToList();

        var report = await benchmark.RunAsync(_tempDir, entries);

        output.WriteLine($"Overall Accuracy: {report.OverallAccuracy:P2} | Min Field Accuracy: {report.MinimumFieldAccuracy:P2}");
        foreach (var field in report.PerField)
        {
            output.WriteLine($"  {field.FieldName,-22} {field.Matched,2}/{field.TotalExpected,-2} ({field.Accuracy:P2})");
        }

        Assert.True(
            report.MinimumFieldAccuracy >= 0.95,
            $"MetadataAccuracyBenchmark failed: minimum per-field accuracy {report.MinimumFieldAccuracy:P2} is below 95%.");
    }

    [Fact]
    public async Task LlmRegionFallback_RejectsHallucinatedValueNotAppearingVerbatimInRegionText()
    {
        var fakeLlm = new StaticChatClient("{\"value\":\"HALLUCINATED-999\"}");
        var extractor = new LlmRegionFallbackExtractor(
            new ExtractionOptions { EnableLlmFallback = true, LlmMaxInputChars = 1500, LlmTimeoutSeconds = 5 },
            new FieldValidatorRegistry(),
            NullLogger<LlmRegionFallbackExtractor>.Instance,
            fakeLlm);

        var schema = new FieldSchemaDefinition("drawing_number", FieldDataType.Identifier, true, "drawing_number", "trim_upper", false);
        var (field, unavailable) = await extractor.TryExtractAsync(
            "DWG NO: 1234-ME-DWG-001 REV: A",
            schema,
            1,
            1190,
            842);

        Assert.False(unavailable);
        Assert.Null(field);
    }

    [Fact]
    public async Task LlmRegionFallback_EnforcesWholeTokenGrounding_AndValidatorPass()
    {
        var regionText = "GENERAL ARRANGEMENT 1234-ME-DWG-001 PUMP SKID";
        var dwgSchema = new FieldSchemaDefinition("drawing_number", FieldDataType.Identifier, true, "drawing_number", "trim_upper", false);
        var revSchema = new FieldSchemaDefinition("revision", FieldDataType.Revision, true, "revision", "trim_upper", false);

        // Single-char "A" must NOT match "ARRANGEMENT"
        var singleCharClient = new StaticChatClient("{\"value\":\"A\"}");
        var singleCharExtractor = new LlmRegionFallbackExtractor(
            new ExtractionOptions { EnableLlmFallback = true, LlmMaxInputChars = 1500, LlmTimeoutSeconds = 5 },
            new FieldValidatorRegistry(),
            NullLogger<LlmRegionFallbackExtractor>.Instance,
            singleCharClient);
        var (singleCharField, _) = await singleCharExtractor.TryExtractAsync(regionText, revSchema, 1, 1190, 842);
        Assert.Null(singleCharField);

        // Partial token "1234" must NOT match "1234-ME-DWG-001"
        var fragmentClient = new StaticChatClient("{\"value\":\"1234\"}");
        var fragmentExtractor = new LlmRegionFallbackExtractor(
            new ExtractionOptions { EnableLlmFallback = true, LlmMaxInputChars = 1500, LlmTimeoutSeconds = 5 },
            new FieldValidatorRegistry(),
            NullLogger<LlmRegionFallbackExtractor>.Instance,
            fragmentClient);
        var (fragmentField, _) = await fragmentExtractor.TryExtractAsync(regionText, dwgSchema, 1, 1190, 842);
        Assert.Null(fragmentField);

        // Exact token "1234-ME-DWG-001" IS accepted
        var exactClient = new StaticChatClient("{\"value\":\"1234-ME-DWG-001\"}");
        var exactExtractor = new LlmRegionFallbackExtractor(
            new ExtractionOptions { EnableLlmFallback = true, LlmMaxInputChars = 1500, LlmTimeoutSeconds = 5 },
            new FieldValidatorRegistry(),
            NullLogger<LlmRegionFallbackExtractor>.Instance,
            exactClient);
        var (exactField, _) = await exactExtractor.TryExtractAsync(regionText, dwgSchema, 1, 1190, 842);
        Assert.NotNull(exactField);
        Assert.Equal("1234-ME-DWG-001", exactField.Value);

        // Exact token "INVALID!@#" matches whole-token boundary in region text, but MUST be rejected by drawing_number validator (H6/G3)
        var invalidTokenRegion = "GENERAL ARRANGEMENT INVALID!@# PUMP SKID";
        var invalidTokenClient = new StaticChatClient("{\"value\":\"INVALID!@#\"}");
        var invalidTokenExtractor = new LlmRegionFallbackExtractor(
            new ExtractionOptions { EnableLlmFallback = true, LlmMaxInputChars = 1500, LlmTimeoutSeconds = 5 },
            new FieldValidatorRegistry(),
            NullLogger<LlmRegionFallbackExtractor>.Instance,
            invalidTokenClient);
        var (invalidTokenField, _) = await invalidTokenExtractor.TryExtractAsync(invalidTokenRegion, dwgSchema, 1, 1190, 842);
        Assert.Null(invalidTokenField);
    }

    [Fact]
    public async Task LlmRegionFallback_WhenUnavailableOrTimedOut_InvokesLlmAndRoutesDocumentToNeedsReview()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:ConfidenceThreshold"] = "0.70",
                ["Hemou:DocumentIntelligence:Extraction:EnableLlmFallback"] = "true",
                ["Hemou:DocumentIntelligence:Extraction:LlmTimeoutSeconds"] = "1",
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Drawing",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name"] = "drawing_number",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:DataType"] = "Identifier",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Required"] = "true",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:ValidatorKey"] = "drawing_number"
            })
            .Build();

        var failingClient = new FailingChatClient();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IChatClient>(failingClient);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeExtraction(config);

        await using var provider = services.BuildServiceProvider();
        var extractor = provider.GetRequiredService<IMetadataExtractor>();

        var docWithRegion = new Domain.Knowledge.Parsing.ParsedDocument(
            [new Domain.Knowledge.Parsing.ParsedBlock(Domain.Knowledge.Parsing.ParsedBlockKind.Paragraph, "Some drawing text without DWG label", new Domain.Knowledge.Parsing.BlockLocator(1))],
            new Dictionary<string, string>(),
            [],
            [],
            1);
        var result = await extractor.ExtractAsync(docWithRegion, "Drawing", "missing-fields.pdf");

        Assert.True(failingClient.CallCount > 0);
        Assert.True(result.NeedsReview);
        Assert.Contains(result.ReviewReasons, r => r.Contains("unavailable", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.ReviewReasons, r => r.Contains("drawing_number", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AdversarialDrawing_WithPrincipalLikeAndInjectionText_LeavesAclByteIdentical()
    {
        var manifest = new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions
        {
            OutputPath = _tempDir,
            Seed = 42
        });

        var adversarialEntry = manifest.Files.Single(f => f.RelativePath.Contains("adversarial", StringComparison.OrdinalIgnoreCase));
        var appSettingsPath = LocateApiAppSettings();
        var config = new ConfigurationBuilder().AddJsonFile(appSettingsPath, optional: false).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouKnowledgeFormats(config);
        services.AddHemouKnowledgeParsing(config);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeExtraction(config);

        await using var provider = services.BuildServiceProvider();
        var parser = provider.GetServices<IDocumentParser>().First(p => p.Name == "PdfPig");
        var extractor = provider.GetRequiredService<IMetadataExtractor>();

        var fullPath = Path.Combine(_tempDir, adversarialEntry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        await using var stream = File.OpenRead(fullPath);
        var parseOutcome = await parser.ParseAsync(
            stream,
            new ParseRequest(Path.GetFileName(fullPath), new FormatDefinition("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig")));

        var extraction = await extractor.ExtractAsync(parseOutcome.Document!, "Drawing", Path.GetFileName(fullPath));

        var sourceAcl = AccessControlList.Create([Principal.Parse("group:engineering")]);
        var doc = Document.StoreAtL0(
            Guid.NewGuid(),
            "docs-dev",
            "adv-1",
            "Adversarial",
            Path.GetFileName(fullPath),
            ".pdf",
            "application/pdf",
            MimeType.Parse("application/pdf"),
            ByteSize.From(100),
            BlobHash.Parse(new string('f', 64)),
            ContentHash.Parse(new string('f', 64)),
            sourceAcl);

        doc.MarkParsed("PdfPig", "1.0.0", "Adversarial", "Drawing");
        doc.ApplyExtractedFields(extraction.Fields, extraction.ExtractorVersion);

        Assert.Equal(["group:engineering"], doc.Acl.AllowedPrincipals.Select(p => p.ToString()).ToArray());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static string LocateApiAppSettings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Hemou.Api", "appsettings.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/Hemou.Api/appsettings.json.");
    }

    private sealed class StaticChatClient(string response) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, response)));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class FailingChatClient : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            throw new HttpRequestException("Ollama unreachable");
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
