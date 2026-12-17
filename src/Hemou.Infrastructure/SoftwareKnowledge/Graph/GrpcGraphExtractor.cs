using System.Text;
using System.Text.RegularExpressions;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Declared gRPC endpoints from <c>.proto</c> files (Service -OwnsEndpoint-&gt; <c>endpoint:grpc:{pkg.Svc}/{Method}</c>,
/// Endpoint -UsesPayloadSchema-&gt; request/response message schemas) and inferred gRPC client calls: a literal
/// <c>"/pkg.Svc/Method"</c> path (0.9), or a generated <c>{Svc}Client</c> plus <c>.{Method}Async(</c> resolved
/// against the protos of this slice (0.7). A generated client of an unknown service yields an unresolved target.
/// Vendored protos (<c>vendor/</c>, <c>third_party/</c>, <c>external/</c>) are ignored.
/// </summary>
public sealed partial class GrpcGraphExtractor(ILogger<GrpcGraphExtractor> logger) : IServiceGraphExtractor
{
    public const double LiteralClientConfidence = 0.9;
    public const double GeneratedClientConfidence = 0.7;
    public const double UnresolvedClientConfidence = 0.3;

    public ValueTask<GraphExtractionResult> ExtractAsync(GraphExtractionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var assertions = new List<NodeAssertion>();
        var edges = new List<GraphEdge>();
        var catalog = new Dictionary<string, (string FullName, HashSet<string> Methods)>(StringComparer.Ordinal);
        foreach (var file in context.Files.Where(f => GraphExtractionSupport.HasExtension(f, ".proto") && !GraphExtractionSupport.IsVendored(f)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                ExtractProto(context, file, assertions, edges, catalog);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Skipping gRPC graph facts from {Path}.", file.Path.Value);
            }
        }

        foreach (var file in context.Files.Where(f =>
                     GraphExtractionSupport.HasExtension(f, ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".py", ".go", ".java", ".kt") &&
                     !GraphExtractionSupport.IsVendored(f)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                ExtractClients(context, file, edges, catalog);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Skipping gRPC client facts from {Path}.", file.Path.Value);
            }
        }

        return ValueTask.FromResult(new GraphExtractionResult(assertions, edges));
    }

    private static void ExtractProto(
        GraphExtractionContext context,
        GraphSourceFile file,
        List<NodeAssertion> assertions,
        List<GraphEdge> edges,
        Dictionary<string, (string FullName, HashSet<string> Methods)> catalog)
    {
        var text = StripComments(GraphExtractionSupport.GetText(file));
        var package = PackageRegex().Match(text) is { Success: true } p ? p.Groups["package"].Value : null;
        foreach (Match serviceMatch in ServiceRegex().Matches(text))
        {
            var serviceName = serviceMatch.Groups["service"].Value;
            var fullName = package is null ? serviceName : $"{package}.{serviceName}";
            var bodyStart = serviceMatch.Index + serviceMatch.Length;
            var body = text[bodyStart..FindBlockEnd(text, bodyStart)];
            var methods = new HashSet<string>(StringComparer.Ordinal);
            catalog[serviceName] = (fullName, methods);

            foreach (Match rpc in RpcRegex().Matches(body))
            {
                var method = rpc.Groups["method"].Value;
                methods.Add(method);
                var endpointKey = CanonicalNodeKey.GrpcEndpoint(fullName, method);
                var evidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.LineAt(text, bodyStart + rpc.Index));
                assertions.Add(new NodeAssertion(endpointKey, $"{serviceName}/{method}", GraphProvenance.Declared, 1.0, evidence));
                edges.Add(new GraphEdge(context.OwningService, endpointKey, GraphEdgeKind.OwnsEndpoint, GraphProtocol.Grpc, evidence, GraphProvenance.Declared, 1.0));

                foreach (var messageType in new[] { rpc.Groups["input"].Value, rpc.Groups["output"].Value }.Distinct(StringComparer.Ordinal))
                {
                    var schemaKey = MessageSchemaKey(package, messageType);
                    assertions.Add(new NodeAssertion(schemaKey, schemaKey.DefaultDisplayName, GraphProvenance.Declared, 1.0, evidence));
                    edges.Add(new GraphEdge(endpointKey, schemaKey, GraphEdgeKind.UsesPayloadSchema, GraphProtocol.Grpc, evidence, GraphProvenance.Declared, 1.0));
                }
            }
        }
    }

    private static void ExtractClients(
        GraphExtractionContext context,
        GraphSourceFile file,
        List<GraphEdge> edges,
        Dictionary<string, (string FullName, HashSet<string> Methods)> catalog)
    {
        var text = GraphExtractionSupport.GetText(file);
        foreach (Match literal in LiteralPathRegex().Matches(text))
        {
            edges.Add(new GraphEdge(
                context.OwningService,
                CanonicalNodeKey.GrpcEndpoint(literal.Groups["service"].Value, literal.Groups["method"].Value),
                GraphEdgeKind.Calls,
                GraphProtocol.Grpc,
                GraphExtractionSupport.Evidence(file, GraphExtractionSupport.LineAt(text, literal.Index)),
                GraphProvenance.Inferred,
                LiteralClientConfidence));
        }

        foreach (var (serviceName, entry) in catalog)
        {
            var clientIndex = text.IndexOf(serviceName + "Client", StringComparison.Ordinal);
            if (clientIndex < 0)
                continue;

            foreach (Match call in MethodCallRegex().Matches(text))
            {
                var method = call.Groups["method"].Value;
                if (!entry.Methods.Contains(method))
                    continue;

                edges.Add(new GraphEdge(
                    context.OwningService,
                    CanonicalNodeKey.GrpcEndpoint(entry.FullName, method),
                    GraphEdgeKind.Calls,
                    GraphProtocol.Grpc,
                    GraphExtractionSupport.Evidence(file, GraphExtractionSupport.LineAt(text, call.Index)),
                    GraphProvenance.Inferred,
                    GeneratedClientConfidence));
            }
        }

        foreach (Match generated in GeneratedClientRegex().Matches(text))
        {
            var serviceName = generated.Groups["service"].Value;
            if (catalog.ContainsKey(serviceName))
                continue;

            edges.Add(new GraphEdge(
                context.OwningService,
                CanonicalNodeKey.Unresolved(GraphNodeKind.Endpoint, $"grpc:{serviceName}"),
                GraphEdgeKind.Calls,
                GraphProtocol.Grpc,
                GraphExtractionSupport.Evidence(file, GraphExtractionSupport.LineAt(text, generated.Index)),
                GraphProvenance.Unresolved,
                UnresolvedClientConfidence));
        }
    }

    private static CanonicalNodeKey MessageSchemaKey(string? package, string messageType)
    {
        var type = messageType.TrimStart('.');
        var lastDot = type.LastIndexOf('.');
        return lastDot > 0
            ? CanonicalNodeKey.Schema(type[..lastDot], type[(lastDot + 1)..], null)
            : CanonicalNodeKey.Schema(package ?? "default", type, null);
    }

    private static int FindBlockEnd(string text, int start)
    {
        var depth = 1;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}' && --depth == 0)
            {
                return i;
            }
        }

        return text.Length;
    }

    /// <summary>Blanks <c>//</c> and <c>/* */</c> comments while preserving offsets and newlines.</summary>
    private static string StripComments(string text)
    {
        var builder = new StringBuilder(text);
        var i = 0;
        while (i < builder.Length - 1)
        {
            if (builder[i] == '/' && builder[i + 1] == '/')
            {
                while (i < builder.Length && builder[i] != '\n')
                    builder[i++] = ' ';
            }
            else if (builder[i] == '/' && builder[i + 1] == '*')
            {
                while (i < builder.Length && !(builder[i] == '*' && i + 1 < builder.Length && builder[i + 1] == '/'))
                {
                    if (builder[i] != '\n')
                        builder[i] = ' ';
                    i++;
                }

                for (var k = 0; k < 2 && i < builder.Length; k++)
                    builder[i++] = ' ';
            }
            else
            {
                i++;
            }
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"^\s*package\s+(?<package>[A-Za-z_][\w.]*)\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PackageRegex();

    [GeneratedRegex(@"\bservice\s+(?<service>[A-Za-z_]\w*)\s*\{", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ServiceRegex();

    [GeneratedRegex(@"\brpc\s+(?<method>[A-Za-z_]\w*)\s*\(\s*(?:stream\s+)?(?<input>\.?[A-Za-z_][\w.]*)\s*\)\s*returns\s*\(\s*(?:stream\s+)?(?<output>\.?[A-Za-z_][\w.]*)\s*\)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RpcRegex();

    [GeneratedRegex(@"['""`]/(?<service>(?:[a-z_][\w]*\.)+[A-Z]\w*)/(?<method>[A-Za-z_]\w*)['""`]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LiteralPathRegex();

    [GeneratedRegex(@"\.(?<method>[A-Z]\w*?)(?:Async)?\s*\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MethodCallRegex();

    [GeneratedRegex(@"\b(?<service>[A-Z]\w*)\.\k<service>Client\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GeneratedClientRegex();
}
