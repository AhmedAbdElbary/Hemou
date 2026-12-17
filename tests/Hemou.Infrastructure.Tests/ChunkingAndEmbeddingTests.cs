using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class ChunkingAndEmbeddingTests
{
    [Fact]
    public void IndexProfileOptions_PerProfileModelAndDimensions_SucceedsValidation_AndZeroDimsFails()
    {
        var validConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Knowledge:IndexProfiles:code:EmbeddingModel"] = "nomic-embed-text",
                ["Hemou:Knowledge:IndexProfiles:code:EmbeddingDimensions"] = "768",
                ["Hemou:Knowledge:IndexProfiles:code:FullTextConfig"] = "simple",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:TargetTokens"] = "300",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:OverlapTokens"] = "40"
            })
            .Build();

        var validServices = new ServiceCollection();
        validServices.AddHemouAi(validConfig);
        validServices.AddHemouRetrieval(validConfig);
        using (var validProvider = validServices.BuildServiceProvider())
        {
            var opts = validProvider.GetRequiredService<IOptions<IndexProfileOptions>>().Value;
            Assert.Equal(768, opts["code"].EmbeddingDimensions);
        }

        var invalidConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "0",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50"
            })
            .Build();

        var invalidServices = new ServiceCollection();
        invalidServices.AddHemouAi(invalidConfig);
        invalidServices.AddHemouRetrieval(invalidConfig);
        using var invalidProvider = invalidServices.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            invalidProvider.GetRequiredService<IOptions<IndexProfileOptions>>().Value);
    }

    [Fact]
    public void IndexProfileOptions_InvalidChunkingBudget_FailsValidation()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "100",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "80",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "20"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHemouAi(config);
        services.AddHemouRetrieval(config);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<IndexProfileOptions>>().Value);
    }

    [Fact]
    public void StructureAwareChunker_RespectsBudget_ExcludesHeadersFooters_AndOverlapsOnlyWithinSection()
    {
        var tokenCounter = new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions
        {
            CharsPerToken = 3.5,
            SafetyMarginRatio = 0.05
        }));

        var chunker = new StructureAwareChunker(tokenCounter);
        var budget = new ChunkingBudget(targetTokens: 20, maxTokens: 35, overlapTokens: 6);

        var blocks = new List<ParsedBlock>
        {
            new(ParsedBlockKind.Header, "ACME Confidential Header", new BlockLocator(PageNumber: 1)),
            new(ParsedBlockKind.Paragraph, "Alpha one two three four five six seven eight nine ten eleven twelve thirteen.", new BlockLocator(StartLine: 1), SectionPath: "Spec > Sec1"),
            new(ParsedBlockKind.Paragraph, "Beta fourteen fifteen sixteen seventeen eighteen nineteen twenty twenty-one.", new BlockLocator(StartLine: 3), SectionPath: "Spec > Sec1"),
            new(ParsedBlockKind.Paragraph, "Gamma unique section two content starts cleanly here.", new BlockLocator(StartLine: 6), SectionPath: "Spec > Sec2"),
            new(ParsedBlockKind.Footer, "Page 1 Footer", new BlockLocator(PageNumber: 1))
        };

        var doc = new ParsedDocument(blocks, new Dictionary<string, string>(), [], [], 1);
        var chunks = chunker.Chunk(doc, budget, "Piping Spec");

        Assert.True(chunks.Count >= 3);
        Assert.All(chunks, c =>
        {
            Assert.True(c.TokenCount <= budget.MaxTokens, $"Chunk exceeded MaxTokens: {c.TokenCount}");
            Assert.DoesNotContain("ACME Confidential Header", c.Content);
            Assert.DoesNotContain("Page 1 Footer", c.Content);
            Assert.StartsWith("Piping Spec\n", c.EmbeddingText);
            Assert.False(c.Content.StartsWith("Piping Spec\n", StringComparison.Ordinal));
        });

        var sec1Chunks = chunks.Where(c => c.SectionPath == "Spec > Sec1").ToList();
        var sec2First = chunks.First(c => c.SectionPath == "Spec > Sec2");

        Assert.True(sec1Chunks.Count >= 2);
        // Second chunk in Sec1 should carry trailing overlap from first chunk in Sec1
        Assert.Contains("thirteen.", sec1Chunks[1].Content);
        // First chunk in Sec2 must NOT carry overlap from Sec1
        Assert.DoesNotContain("twenty-one.", sec2First.Content);
        Assert.StartsWith("Piping Spec\nSpec > Sec2\n\n", sec2First.EmbeddingText);
    }

    [Fact]
    public void StructureAwareChunker_OversizedSingleWord_NeverExceedsMaxTokensAndPreservesContent()
    {
        var tokenCounter = new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions
        {
            CharsPerToken = 3.5,
            SafetyMarginRatio = 0.05
        }));

        var chunker = new StructureAwareChunker(tokenCounter);
        var budget = new ChunkingBudget(targetTokens: 400, maxTokens: 512, overlapTokens: 50);

        var longWord = new string('x', 2000);
        var doc = new ParsedDocument(
            [new ParsedBlock(ParsedBlockKind.Paragraph, longWord, new BlockLocator(StartLine: 1))],
            new Dictionary<string, string>(),
            [],
            [],
            1);

        var chunks = chunker.Chunk(doc, budget, "LongWord");

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c => Assert.True(c.TokenCount <= budget.MaxTokens, $"TokenCount {c.TokenCount} > {budget.MaxTokens}"));
        Assert.Equal(longWord, string.Concat(chunks.Select(c => c.Content)));
    }

    [Fact]
    public async Task BatchEmbeddingService_SplitsIntoBatches_AndRejectsDimensionMismatch()
    {
        var profileProvider = new StaticProfileProvider(new IndexProfileDescriptor(
            "docs", "qwen3-embedding:0.6b", 4, "english", 400, 512, 50));

        var generator = new CountingFakeEmbeddingGenerator(dims: 4);
        var service = new BatchEmbeddingService(
            generator,
            profileProvider,
            Options.Create(new EmbeddingBatchOptions { EmbeddingBatchSize = 2 }));

        var result = await service.EmbedAsync(["a", "b", "c", "d", "e"], "docs");

        Assert.Equal(3, result.CallCount);
        Assert.Equal(5, result.Vectors.Count);
        Assert.All(result.Vectors, v => Assert.Equal(4, v.Length));

        var badGenerator = new CountingFakeEmbeddingGenerator(dims: 3);
        var badService = new BatchEmbeddingService(
            badGenerator,
            profileProvider,
            Options.Create(new EmbeddingBatchOptions { EmbeddingBatchSize = 2 }));

        await Assert.ThrowsAsync<EmbeddingDimensionMismatchException>(() =>
            badService.EmbedAsync(["a"], "docs"));
    }

    private sealed class StaticProfileProvider(IndexProfileDescriptor descriptor) : IIndexProfileProvider
    {
        public IndexProfileDescriptor Get(string profileName) => descriptor;
    }

    private sealed class CountingFakeEmbeddingGenerator(int dims) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = values.Select(_ =>
            {
                var vec = new float[dims];
                if (dims > 0)
                    vec[0] = 0.5f;
                return new Embedding<float>(vec);
            }).ToArray();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
