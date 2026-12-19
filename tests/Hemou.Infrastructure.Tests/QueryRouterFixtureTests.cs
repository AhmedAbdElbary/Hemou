using System.Text.Json;
using System.Text.Json.Serialization;
using Hemou.Application.Retrieval;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

// CI-enforced routing regression suite: every fixture asserts the exact profile set, reason and typed filters.
public sealed class QueryRouterFixtureTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Lazy<IReadOnlyList<RoutingFixture>> Fixtures = new(LoadFixtures);

    public static TheoryData<string> FixtureIds()
    {
        var data = new TheoryData<string>();
        foreach (var fixture in Fixtures.Value)
            data.Add(fixture.Id);
        return data;
    }

    [Fact]
    public void Fixture_suite_has_at_least_25_unique_cases()
    {
        Assert.True(Fixtures.Value.Count >= 25, $"Expected at least 25 routing fixtures, found {Fixtures.Value.Count}.");
        Assert.Equal(Fixtures.Value.Count, Fixtures.Value.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(FixtureIds))]
    public async Task Router_matches_fixture(string id)
    {
        var fixture = Fixtures.Value.Single(f => f.Id == id);
        var chatClient = new RecordingChatClient();
        var router = CreateRouter(fixture.DefaultProfiles, fixture.ConfiguredProfiles, enableLlm: false, chatClient);
        var filter = fixture.Filter is null
            ? null
            : new RetrievalFilter(fixture.Filter.DocumentType, fixture.Filter.Source, fixture.Filter.IncludeSuperseded);

        var plan = await router.RouteAsync(fixture.Query, filter, fixture.Scopes, CancellationToken.None);

        var expected = fixture.Expected;
        Assert.Equal(expected.Profiles, plan.TargetProfiles);
        Assert.Equal(expected.Reason, plan.Reason);
        Assert.Equal(expected.UseStructuredQuery, plan.UseStructuredQuery);

        var expectedFilter = expected.TypedFilter ?? new FixtureFilter(null, null, false);
        Assert.Equal(expectedFilter.DocumentType, plan.TypedFilters.DocumentType);
        Assert.Equal(expectedFilter.Source, plan.TypedFilters.Source);
        Assert.Equal(expectedFilter.IncludeSuperseded, plan.TypedFilters.IncludeSuperseded);

        var expectedPredicates = (expected.StructuredPredicates ?? [])
            .Select(p => $"{p.Field}|{p.Operator}|{p.Value}")
            .ToArray();
        var actualPredicates = (plan.StructuredPredicates ?? [])
            .Select(p => $"{p.FieldName}|{p.Operator}|{p.Value}")
            .ToArray();
        Assert.Equal(expectedPredicates, actualPredicates);

        Assert.Equal(0, chatClient.Calls);
    }

    [Fact]
    public async Task Llm_classification_is_never_invoked_when_disabled()
    {
        var chatClient = new RecordingChatClient(response: "code");
        var router = CreateRouter(null, null, enableLlm: false, chatClient);

        var plan = await router.RouteAsync("Tell me about refunds", null, null, CancellationToken.None);

        Assert.Equal(0, chatClient.Calls);
        Assert.Equal(RoutingReason.Fallback, plan.Reason);
        Assert.Equal(["docs", "code", "api_specs"], plan.TargetProfiles);
    }

    [Fact]
    public async Task Llm_classification_is_used_only_when_rules_are_ambiguous()
    {
        var chatClient = new RecordingChatClient(response: "api_specs, code");
        var router = CreateRouter(null, null, enableLlm: true, chatClient);

        var ambiguous = await router.RouteAsync("Tell me about refunds", null, null, CancellationToken.None);
        var ruled = await router.RouteAsync("What is the travel expense policy?", null, null, CancellationToken.None);

        Assert.Equal(1, chatClient.Calls);
        Assert.Equal(RoutingReason.LlmClassified, ambiguous.Reason);
        Assert.Equal(["code", "api_specs"], ambiguous.TargetProfiles);
        Assert.Equal(RoutingReason.DocsIntent, ruled.Reason);
    }

    [Fact]
    public async Task Llm_timeout_falls_back_to_deterministic_routing()
    {
        var chatClient = new RecordingChatClient(response: "code", delay: TimeSpan.FromSeconds(30));
        var router = CreateRouter(null, null, enableLlm: true, chatClient, timeoutSeconds: 1);

        var plan = await router.RouteAsync("Tell me about refunds", null, null, CancellationToken.None);

        Assert.Equal(1, chatClient.Calls);
        Assert.Equal(RoutingReason.Fallback, plan.Reason);
        Assert.Equal(["docs", "code", "api_specs"], plan.TargetProfiles);
    }

    [Fact]
    public async Task Llm_failure_falls_back_to_deterministic_routing()
    {
        var chatClient = new RecordingChatClient(failure: new InvalidOperationException("provider down"));
        var router = CreateRouter(null, null, enableLlm: true, chatClient);

        var plan = await router.RouteAsync("Tell me about refunds", null, null, CancellationToken.None);

        Assert.Equal(RoutingReason.Fallback, plan.Reason);
        Assert.Equal(["docs", "code", "api_specs"], plan.TargetProfiles);
    }

    [Fact]
    public async Task Llm_classification_cannot_select_unpermitted_profiles()
    {
        var chatClient = new RecordingChatClient(response: "api_specs");
        var router = CreateRouter(["docs", "code"], null, enableLlm: true, chatClient);

        var plan = await router.RouteAsync("Tell me about refunds", null, null, CancellationToken.None);

        Assert.Equal(RoutingReason.Fallback, plan.Reason);
        Assert.Equal(["docs", "code"], plan.TargetProfiles);
    }

    [Fact]
    public async Task Caller_cancellation_is_propagated_from_llm_classification()
    {
        var chatClient = new RecordingChatClient(response: "code", delay: TimeSpan.FromSeconds(30));
        var router = CreateRouter(null, null, enableLlm: true, chatClient, timeoutSeconds: 30);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => router.RouteAsync("Tell me about refunds", null, null, cts.Token));
    }

    private static RuleAndLlmQueryRouter CreateRouter(
        string[]? defaultProfiles,
        string[]? configuredProfiles,
        bool enableLlm,
        IChatClient chatClient,
        int timeoutSeconds = 2)
    {
        var routerOptions = new QueryRouterOptions
        {
            EnableLlmClassification = enableLlm,
            LlmTimeoutSeconds = timeoutSeconds,
            DefaultProfiles = defaultProfiles ?? []
        };

        var profiles = new IndexProfileOptions();
        foreach (var name in configuredProfiles ?? ["docs", "code", "api_specs"])
            profiles[name] = new IndexProfileItemOptions();

        return new RuleAndLlmQueryRouter(
            Options.Create(routerOptions),
            Options.Create(profiles),
            new StructuredQuestionDetector(),
            NullLogger<RuleAndLlmQueryRouter>.Instance,
            chatClient);
    }

    private static IReadOnlyList<RoutingFixture> LoadFixtures()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Routing", "routing-fixtures.json");
        var fixtures = JsonSerializer.Deserialize<List<RoutingFixture>>(File.ReadAllText(path), JsonOptions);
        return fixtures ?? throw new InvalidOperationException("Routing fixtures could not be loaded.");
    }

    private sealed record RoutingFixture(
        string Id,
        string Query,
        string[]? Scopes,
        FixtureFilter? Filter,
        string[]? DefaultProfiles,
        string[]? ConfiguredProfiles,
        FixtureExpectation Expected);

    private sealed record FixtureFilter(string? DocumentType, string? Source, bool IncludeSuperseded);

    private sealed record FixtureExpectation(
        string[] Profiles,
        RoutingReason Reason,
        bool UseStructuredQuery,
        FixtureFilter? TypedFilter,
        FixturePredicate[]? StructuredPredicates);

    private sealed record FixturePredicate(string Field, MetadataFilterOperator Operator, string Value);

    private sealed class RecordingChatClient(
        string response = "",
        TimeSpan? delay = null,
        Exception? failure = null) : IChatClient
    {
        private int _calls;

        public int Calls => _calls;

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (delay is { } d)
                await Task.Delay(d, cancellationToken);
            if (failure is not null)
                throw failure;
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, response));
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
