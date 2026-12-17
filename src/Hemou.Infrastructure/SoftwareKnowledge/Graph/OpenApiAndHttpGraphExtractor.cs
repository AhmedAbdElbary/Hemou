using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Declared HTTP endpoints from OpenAPI (Service -OwnsEndpoint-&gt; Endpoint, Endpoint -UsesPayloadSchema-&gt; Schema)
/// and inferred HTTP client calls from source literals (C# <c>HttpClient</c>, JS/TS <c>fetch</c>/<c>axios</c>,
/// Python <c>requests</c>/<c>httpx</c>). A client URL whose host identifies a service yields an inferred
/// Calls edge to that service's normalized endpoint; a URL without a resolvable host yields an unresolved target.
/// </summary>
public sealed partial class OpenApiAndHttpGraphExtractor(
    IServiceIdentityResolver identityResolver,
    IOptions<ApiContractParsingOptions> parsingOptions,
    ILogger<OpenApiAndHttpGraphExtractor> logger) : IServiceGraphExtractor
{
    public const double ResolvedClientConfidence = 0.8;
    public const double UnresolvedClientConfidence = 0.3;

    private static readonly string[] HttpMethods = ["get", "put", "post", "delete", "patch", "head", "options", "trace"];

    public ValueTask<GraphExtractionResult> ExtractAsync(GraphExtractionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var assertions = new List<NodeAssertion>();
        var edges = new List<GraphEdge>();
        foreach (var file in context.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (GraphExtractionSupport.IsVendored(file))
                continue;

            try
            {
                if (GraphExtractionSupport.HasExtension(file, ".yaml", ".yml", ".json"))
                {
                    if (ApiContractFileDetector.Detect(file.Path.Value, file.Content.Span) == ContractKind.OpenApi)
                        ExtractOpenApi(context, file, assertions, edges, cancellationToken);
                }
                else if (GraphExtractionSupport.HasExtension(file, ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".py"))
                {
                    ExtractClientCalls(context, file, edges);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Skipping HTTP graph facts from {Path}.", file.Path.Value);
            }
        }

        return ValueTask.FromResult(new GraphExtractionResult(assertions, edges));
    }

    private void ExtractOpenApi(
        GraphExtractionContext context,
        GraphSourceFile file,
        List<NodeAssertion> assertions,
        List<GraphEdge> edges,
        CancellationToken cancellationToken)
    {
        var root = GraphExtractionSupport.ReadDocument(file, parsingOptions.Value, cancellationToken);
        if (root["paths"] is not JsonObject paths)
            return;

        var text = GraphExtractionSupport.GetText(file);
        var info = root["info"];
        var version = GraphExtractionSupport.GetString(info, "version");
        var declaredOwner = GraphExtractionSupport.GetString(root, "x-service") ?? GraphExtractionSupport.GetString(info, "x-service");
        var owner = declaredOwner is null ? context.OwningService : identityResolver.ResolveService(declaredOwner);
        if (declaredOwner is not null)
        {
            assertions.Add(new NodeAssertion(
                owner,
                owner.DefaultDisplayName,
                GraphProvenance.Declared,
                1.0,
                GraphExtractionSupport.Evidence(file, GraphExtractionSupport.FindLine(text, "x-service")),
                [declaredOwner]));
        }

        foreach (var (route, pathNode) in paths)
        {
            if (GraphExtractionSupport.Deref(pathNode, root) is not JsonObject pathItem)
                continue;

            var routeIndex = text.IndexOf(route, StringComparison.Ordinal);
            foreach (var method in HttpMethods)
            {
                if (pathItem[method] is not JsonObject operation)
                    continue;

                var endpointKey = CanonicalNodeKey.HttpEndpoint(owner, method, route);
                var line = routeIndex < 0
                    ? 1
                    : GraphExtractionSupport.FindLine(text, method + ":", routeIndex);
                var evidence = GraphExtractionSupport.Evidence(file, line);
                var operationId = GraphExtractionSupport.GetString(operation, "operationId");
                assertions.Add(new NodeAssertion(
                    endpointKey,
                    $"{method.ToUpperInvariant()} {route}",
                    GraphProvenance.Declared,
                    1.0,
                    evidence,
                    operationId is null ? null : [operationId],
                    JsonSerializer.Serialize(new { contract = file.Path.Value, operationId })));
                edges.Add(new GraphEdge(owner, endpointKey, GraphEdgeKind.OwnsEndpoint, GraphProtocol.Http, evidence, GraphProvenance.Declared, 1.0));

                foreach (var schemaName in CollectSchemaRefs(operation).Distinct(StringComparer.Ordinal))
                {
                    var schemaKey = CanonicalNodeKey.Schema(owner.DefaultDisplayName, schemaName, version);
                    var schemaEvidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.FindLine(text, schemaName + ":"));
                    assertions.Add(new NodeAssertion(schemaKey, schemaName, GraphProvenance.Declared, 1.0, schemaEvidence));
                    edges.Add(new GraphEdge(endpointKey, schemaKey, GraphEdgeKind.UsesPayloadSchema, GraphProtocol.Http, evidence, GraphProvenance.Declared, 1.0));
                }
            }
        }
    }

    private void ExtractClientCalls(GraphExtractionContext context, GraphSourceFile file, List<GraphEdge> edges)
    {
        var text = GraphExtractionSupport.GetText(file);
        foreach (var (method, url, index) in FindClientCalls(file, text))
        {
            var evidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.LineAt(text, index));
            var target = ResolveTarget(method, url);
            if (target is null)
                continue;

            edges.Add(new GraphEdge(
                context.OwningService,
                target,
                GraphEdgeKind.Calls,
                GraphProtocol.Http,
                evidence,
                target.IsUnresolved ? GraphProvenance.Unresolved : GraphProvenance.Inferred,
                target.IsUnresolved ? UnresolvedClientConfidence : ResolvedClientConfidence));
        }
    }

    private CanonicalNodeKey? ResolveTarget(string method, string url)
    {
        var trimmed = url.Trim();
        if (trimmed.Length == 0 || !method.All(char.IsAsciiLetter))
            return null;

        var match = AbsoluteUrlRegex().Match(trimmed);
        if (match.Success)
        {
            var host = match.Groups["host"].Value;
            var at = host.LastIndexOf('@');
            if (at >= 0)
                host = host[(at + 1)..];

            var colon = host.LastIndexOf(':');
            if (colon > 0 && host[(colon + 1)..].All(char.IsAsciiDigit))
                host = host[..colon];

            var service = identityResolver.ResolveHost(host);
            if (service is not null && match.Groups["path"].Value.Length < CanonicalNodeKey.MaxLength / 2)
                return CanonicalNodeKey.HttpEndpoint(service, method, match.Groups["path"].Value);
        }
        else if (!trimmed.StartsWith('/') && !trimmed.StartsWith("${", StringComparison.Ordinal) && !trimmed.StartsWith('{'))
        {
            return null;
        }

        return CanonicalNodeKey.Unresolved(GraphNodeKind.Endpoint, $"http:{method.ToUpperInvariant()} {trimmed}");
    }

    private static IEnumerable<string> CollectSchemaRefs(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (GraphExtractionSupport.RefLeaf(obj) is { } leaf &&
                    obj["$ref"]!.GetValue<string>().Contains("/schemas/", StringComparison.Ordinal))
                {
                    yield return leaf;
                }

                foreach (var (_, child) in obj)
                {
                    foreach (var name in CollectSchemaRefs(child))
                        yield return name;
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    foreach (var name in CollectSchemaRefs(child))
                        yield return name;
                }

                break;
        }
    }

    private static IEnumerable<(string Method, string Url, int Index)> FindClientCalls(GraphSourceFile file, string text)
    {
        if (GraphExtractionSupport.HasExtension(file, ".cs"))
        {
            foreach (Match m in CSharpHttpClientRegex().Matches(text))
                yield return (m.Groups["method"].Value, m.Groups["url"].Value, m.Index);

            foreach (Match m in CSharpRequestMessageRegex().Matches(text))
                yield return (m.Groups["method"].Value, m.Groups["url"].Value, m.Index);
        }
        else if (GraphExtractionSupport.HasExtension(file, ".py"))
        {
            foreach (Match m in PythonHttpRegex().Matches(text))
                yield return (m.Groups["method"].Value, m.Groups["url"].Value, m.Index);
        }
        else
        {
            foreach (Match m in FetchRegex().Matches(text))
            {
                var window = text.Substring(m.Index, Math.Min(300, text.Length - m.Index));
                var methodMatch = FetchMethodRegex().Match(window);
                yield return (methodMatch.Success ? methodMatch.Groups["method"].Value : "GET", m.Groups["url"].Value, m.Index);
            }

            foreach (Match m in AxiosRegex().Matches(text))
                yield return (m.Groups["method"].Value, m.Groups["url"].Value, m.Index);
        }
    }

    [GeneratedRegex(@"^(?<scheme>https?)://(?<host>[^/?#\s]+)(?<path>[^\s]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsoluteUrlRegex();

    [GeneratedRegex(@"\b(?<method>Get|Post|Put|Delete|Patch)(?:String|Stream|ByteArray|FromJson|AsJson)?Async\s*\(\s*(?:\$@|@\$|\$|@)?""(?<url>[^""\r\n]*)""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CSharpHttpClientRegex();

    [GeneratedRegex(@"\bHttpMethod\.(?<method>Get|Post|Put|Delete|Patch|Head|Options)\s*,\s*(?:\$@|@\$|\$|@)?""(?<url>[^""\r\n]*)""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CSharpRequestMessageRegex();

    [GeneratedRegex(@"\bfetch\s*\(\s*(?<q>['""`])(?<url>[^'""`\r\n]*)\k<q>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FetchRegex();

    [GeneratedRegex(@"\bmethod\s*:\s*['""`](?<method>[A-Za-z]+)['""`]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FetchMethodRegex();

    [GeneratedRegex(@"\baxios\.(?<method>get|post|put|delete|patch)\s*(?:<[^>\r\n]*>)?\s*\(\s*(?<q>['""`])(?<url>[^'""`\r\n]*)\k<q>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AxiosRegex();

    [GeneratedRegex(@"\b(?:requests|httpx)\.(?<method>get|post|put|delete|patch)\s*\(\s*f?(?<q>['""])(?<url>[^'""\r\n]*)\k<q>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PythonHttpRegex();
}
