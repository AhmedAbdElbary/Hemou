using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Inferred deployment dependencies from Docker Compose manifests and database connection strings. A compose
/// service that <c>depends_on</c> another application service yields Service -Calls-&gt; Service (protocol
/// <c>other</c>, 0.6); depending on a well-known database image (postgres, mysql, mariadb, mongo, redis) yields
/// Service -ReadsWrites-&gt; <c>datastore:{engine}/{compose service}</c> (0.7). PostgreSQL-style connection strings
/// (<c>Host=...;Database=...</c>) in <c>appsettings*.json</c> yield ReadsWrites to <c>datastore:postgres/{database}</c> (0.6).
/// </summary>
public sealed partial class ManifestAndDbGraphExtractor(
    IServiceIdentityResolver identityResolver,
    IOptions<ApiContractParsingOptions> parsingOptions,
    ILogger<ManifestAndDbGraphExtractor> logger) : IServiceGraphExtractor
{
    public const double ComposeCallConfidence = 0.6;
    public const double ComposeDataStoreConfidence = 0.7;
    public const double ConnectionStringConfidence = 0.6;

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

            var fileName = Path.GetFileName(file.Path.Value);
            try
            {
                if (ComposeFileRegex().IsMatch(fileName))
                {
                    ExtractCompose(file, assertions, edges, cancellationToken);
                }
                else if (AppSettingsFileRegex().IsMatch(fileName))
                {
                    ExtractConnectionStrings(context, file, assertions, edges);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Skipping manifest graph facts from {Path}.", file.Path.Value);
            }
        }

        return ValueTask.FromResult(new GraphExtractionResult(assertions, edges));
    }

    private void ExtractCompose(
        GraphSourceFile file,
        List<NodeAssertion> assertions,
        List<GraphEdge> edges,
        CancellationToken cancellationToken)
    {
        var root = GraphExtractionSupport.ReadDocument(file, parsingOptions.Value, cancellationToken);
        if (root["services"] is not JsonObject services)
            return;

        var text = GraphExtractionSupport.GetText(file);
        var engines = services.ToDictionary(
            s => s.Key,
            s => DataStoreEngine(GraphExtractionSupport.GetString(s.Value, "image")),
            StringComparer.Ordinal);

        foreach (var (serviceName, serviceNode) in services)
        {
            if (engines[serviceName] is not null)
                continue;

            var serviceIndex = Math.Max(0, text.IndexOf(serviceName + ":", StringComparison.Ordinal));
            var source = identityResolver.ResolveService(serviceName);
            foreach (var dependency in ReadDependsOn(serviceNode?["depends_on"]))
            {
                var line = GraphExtractionSupport.FindLine(text, dependency, text.IndexOf("depends_on", serviceIndex, StringComparison.Ordinal) is var at and >= 0 ? at : serviceIndex);
                var evidence = GraphExtractionSupport.Evidence(file, line);
                if (engines.TryGetValue(dependency, out var engine) && engine is not null)
                {
                    var dataStore = CanonicalNodeKey.DataStore(engine, dependency);
                    assertions.Add(new NodeAssertion(
                        dataStore,
                        dependency,
                        GraphProvenance.Inferred,
                        ComposeDataStoreConfidence,
                        GraphExtractionSupport.Evidence(file, GraphExtractionSupport.FindLine(text, dependency + ":")),
                        metadataJson: JsonSerializer.Serialize(new { engine, image = GraphExtractionSupport.GetString(services[dependency], "image") })));
                    edges.Add(new GraphEdge(source, dataStore, GraphEdgeKind.ReadsWrites, IsRelational(engine) ? GraphProtocol.Sql : GraphProtocol.Other, evidence, GraphProvenance.Inferred, ComposeDataStoreConfidence));
                }
                else
                {
                    edges.Add(new GraphEdge(source, identityResolver.ResolveService(dependency), GraphEdgeKind.Calls, GraphProtocol.Other, evidence, GraphProvenance.Inferred, ComposeCallConfidence));
                }
            }
        }
    }

    private static void ExtractConnectionStrings(
        GraphExtractionContext context,
        GraphSourceFile file,
        List<NodeAssertion> assertions,
        List<GraphEdge> edges)
    {
        var text = GraphExtractionSupport.GetText(file);
        foreach (Match match in PostgresConnectionStringRegex().Matches(text))
        {
            var database = match.Groups["database"].Value.Trim();
            if (database.Length == 0 || database.Contains('{', StringComparison.Ordinal))
                continue;

            var dataStore = CanonicalNodeKey.DataStore("postgres", database);
            var evidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.LineAt(text, match.Index));
            assertions.Add(new NodeAssertion(dataStore, database, GraphProvenance.Inferred, ConnectionStringConfidence, evidence));
            edges.Add(new GraphEdge(context.OwningService, dataStore, GraphEdgeKind.ReadsWrites, GraphProtocol.Sql, evidence, GraphProvenance.Inferred, ConnectionStringConfidence));
        }
    }

    private static IEnumerable<string> ReadDependsOn(JsonNode? node) => node switch
    {
        JsonArray array => array.OfType<JsonValue>()
            .Select(v => v.TryGetValue<string>(out var s) ? s.Trim() : null)
            .Where(s => !string.IsNullOrEmpty(s))
            .Select(s => s!),
        JsonObject obj => obj.Select(p => p.Key),
        _ => []
    };

    private static string? DataStoreEngine(string? image)
    {
        if (string.IsNullOrWhiteSpace(image))
            return null;

        var name = image.Trim();
        var at = name.IndexOf('@');
        if (at >= 0)
            name = name[..at];

        name = name[(name.LastIndexOf('/') + 1)..];
        var colon = name.IndexOf(':');
        if (colon >= 0)
            name = name[..colon];

        return name.ToLowerInvariant() switch
        {
            "postgres" or "postgis" or "pgvector" => "postgres",
            "mysql" => "mysql",
            "mariadb" => "mariadb",
            "mongo" or "mongodb" => "mongodb",
            "redis" or "valkey" => "redis",
            _ => null
        };
    }

    private static bool IsRelational(string engine) => engine is "postgres" or "mysql" or "mariadb";

    [GeneratedRegex(@"^(docker-)?compose[\w.-]*\.ya?ml$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComposeFileRegex();

    [GeneratedRegex(@"^appsettings[\w.-]*\.json$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppSettingsFileRegex();

    [GeneratedRegex(@"\bHost\s*=\s*[^;""\r\n]+;[^""\r\n]*?\bDatabase\s*=\s*(?<database>[^;""\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PostgresConnectionStringRegex();
}
