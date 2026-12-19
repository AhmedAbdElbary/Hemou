using System.Text.Json.Nodes;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Declared messaging facts from AsyncAPI 2.x/3.x contracts. AsyncAPI 2.x describes operations from the client's
/// view (<c>subscribe</c> = the application sends, <c>publish</c> = it receives); 3.x uses
/// <c>action: send|receive</c>. Emits Service -Publishes/Consumes-&gt; Channel, Channel -UsesPayloadSchema-&gt;
/// EventMessage and EventMessage -UsesPayloadSchema-&gt; Schema. The owner is the repository's service unless the
/// contract declares <c>x-service</c> (root or <c>info</c>).
/// </summary>
public sealed class AsyncApiGraphExtractor(
    IServiceIdentityResolver identityResolver,
    IOptions<ApiContractParsingOptions> parsingOptions,
    ILogger<AsyncApiGraphExtractor> logger) : IServiceGraphExtractor
{
    public ValueTask<GraphExtractionResult> ExtractAsync(GraphExtractionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var assertions = new List<NodeAssertion>();
        var edges = new List<GraphEdge>();
        foreach (var file in context.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!GraphExtractionSupport.HasExtension(file, ".yaml", ".yml", ".json") ||
                ApiContractFileDetector.Detect(file.Path.Value, file.Content.Span) != ContractKind.AsyncApi)
            {
                continue;
            }

            try
            {
                ExtractFile(context, file, assertions, edges, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Skipping AsyncAPI graph facts from {Path}.", file.Path.Value);
            }
        }

        return ValueTask.FromResult(new GraphExtractionResult(assertions, edges));
    }

    private void ExtractFile(
        GraphExtractionContext context,
        GraphSourceFile file,
        List<NodeAssertion> assertions,
        List<GraphEdge> edges,
        CancellationToken cancellationToken)
    {
        var root = GraphExtractionSupport.ReadDocument(file, parsingOptions.Value, cancellationToken);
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

        var isV2 = (GraphExtractionSupport.GetString(root, "asyncapi") ?? string.Empty).StartsWith('2');
        foreach (var operation in isV2 ? ReadV2Operations(root) : ReadV3Operations(root))
        {
            var (protocol, scope) = ResolveServer(root, operation.Channel, isV2);
            var channelKey = CanonicalNodeKey.Channel(protocol, scope, operation.Address);
            var operationLine = GraphExtractionSupport.FindLine(text, operation.OperationToken);
            var channelEvidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.FindLine(text, operation.Address));
            assertions.Add(new NodeAssertion(channelKey, operation.Address, GraphProvenance.Declared, 1.0, channelEvidence));
            edges.Add(new GraphEdge(
                owner,
                channelKey,
                operation.Sends ? GraphEdgeKind.Publishes : GraphEdgeKind.Consumes,
                protocol,
                GraphExtractionSupport.Evidence(file, operationLine),
                GraphProvenance.Declared,
                1.0));

            foreach (var message in operation.Messages)
            {
                var resolved = GraphExtractionSupport.Deref(message.Node, root);
                var messageName = GraphExtractionSupport.GetString(resolved, "name") ?? message.FallbackName;
                if (messageName is null)
                    continue;

                var eventKey = CanonicalNodeKey.Event(protocol, scope, operation.Address, messageName);
                var messageEvidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.FindLine(text, messageName));
                assertions.Add(new NodeAssertion(eventKey, messageName, GraphProvenance.Declared, 1.0, messageEvidence));
                edges.Add(new GraphEdge(channelKey, eventKey, GraphEdgeKind.UsesPayloadSchema, protocol, messageEvidence, GraphProvenance.Declared, 1.0));

                var payload = resolved?["payload"];
                var schemaName = GraphExtractionSupport.RefLeaf(payload) ?? GraphExtractionSupport.GetString(GraphExtractionSupport.Deref(payload, root), "title");
                if (schemaName is null)
                    continue;

                var schemaKey = CanonicalNodeKey.Schema(operation.Address, schemaName, version);
                var schemaEvidence = GraphExtractionSupport.Evidence(file, GraphExtractionSupport.FindLine(text, schemaName + ":"));
                assertions.Add(new NodeAssertion(schemaKey, schemaName, GraphProvenance.Declared, 1.0, schemaEvidence));
                edges.Add(new GraphEdge(eventKey, schemaKey, GraphEdgeKind.UsesPayloadSchema, protocol, schemaEvidence, GraphProvenance.Declared, 1.0));
            }
        }
    }

    private static IEnumerable<AsyncApiGraphOperation> ReadV3Operations(JsonNode root)
    {
        if (root["operations"] is not JsonObject operations)
            yield break;

        foreach (var (operationId, operationNode) in operations)
        {
            var operation = GraphExtractionSupport.Deref(operationNode, root);
            var action = GraphExtractionSupport.GetString(operation, "action");
            if (action is not ("send" or "receive"))
                continue;

            var channelRef = GraphExtractionSupport.RefLeaf(operation?["channel"]);
            var channel = GraphExtractionSupport.Deref(operation?["channel"], root);
            var address = GraphExtractionSupport.GetString(channel, "address") ?? channelRef;
            if (address is null)
                continue;

            var messages = new List<AsyncApiGraphMessage>();
            if (operation?["messages"] is JsonArray operationMessages && operationMessages.Count > 0)
            {
                messages.AddRange(operationMessages.Select(m => new AsyncApiGraphMessage(m, GraphExtractionSupport.RefLeaf(m))));
            }
            else if (channel?["messages"] is JsonObject channelMessages)
            {
                messages.AddRange(channelMessages.Select(m => new AsyncApiGraphMessage(m.Value, m.Key)));
            }

            yield return new AsyncApiGraphOperation(operationId + ":", address, action == "send", channel, messages);
        }
    }

    private static IEnumerable<AsyncApiGraphOperation> ReadV2Operations(JsonNode root)
    {
        if (root["channels"] is not JsonObject channels)
            yield break;

        foreach (var (address, channelNode) in channels)
        {
            var channel = GraphExtractionSupport.Deref(channelNode, root);
            foreach (var (verb, sends) in new[] { ("subscribe", true), ("publish", false) })
            {
                if (channel?[verb] is not JsonObject operation)
                    continue;

                var message = GraphExtractionSupport.Deref(operation["message"], root);
                var messages = message?["oneOf"] is JsonArray oneOf
                    ? oneOf.Select(m => new AsyncApiGraphMessage(m, GraphExtractionSupport.RefLeaf(m))).ToList()
                    : [new AsyncApiGraphMessage(operation["message"], GraphExtractionSupport.RefLeaf(operation["message"]))];
                yield return new AsyncApiGraphOperation(verb + ":", address, sends, channel, messages);
            }
        }
    }

    private static (GraphProtocol Protocol, string? Scope) ResolveServer(JsonNode root, JsonNode? channel, bool isV2)
    {
        if (root["servers"] is not JsonObject servers || servers.Count == 0)
            return (GraphProtocol.Other, null);

        JsonNode? server = null;
        if (channel?["servers"] is JsonArray channelServers && channelServers.Count > 0)
        {
            var first = channelServers[0];
            server = isV2 && first is JsonValue nameValue && nameValue.TryGetValue<string>(out var serverName)
                ? servers[serverName]
                : GraphExtractionSupport.Deref(first, root);
        }

        server ??= servers.First().Value;
        server = GraphExtractionSupport.Deref(server, root);
        var protocol = (GraphExtractionSupport.GetString(server, "protocol") ?? string.Empty).ToLowerInvariant() switch
        {
            "amqp" or "amqps" => GraphProtocol.Amqp,
            "kafka" or "kafka-secure" => GraphProtocol.Kafka,
            _ => GraphProtocol.Other
        };

        var host = GraphExtractionSupport.GetString(server, isV2 ? "url" : "host") ?? GraphExtractionSupport.GetString(server, "url");
        var pathname = isV2 ? null : GraphExtractionSupport.GetString(server, "pathname");
        return (protocol, NormalizeBrokerScope(host, pathname));
    }

    /// <summary>
    /// Broker scope <c>host[:port][%2F{pathname|vhost}]</c>. Any <c>userinfo@</c> is discarded so credentials never
    /// reach graph identity; only the host is lowercased (port and the case-sensitive vhost/pathname are kept) so
    /// distinct brokers or vhosts never collapse. The path is percent-encoded (as in AMQP URIs) so the scope never
    /// contains the <c>/</c> that separates it from the channel address.
    /// </summary>
    private static string? NormalizeBrokerScope(string? host, string? pathname)
    {
        if (host is null)
            return null;

        var value = host.Trim();
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
            value = value[(scheme + 3)..];

        var query = value.IndexOfAny(['?', '#']);
        if (query >= 0)
            value = value[..query];

        var pathStart = value.IndexOf('/');
        var authority = (pathStart >= 0 ? value[..pathStart] : value).TrimEnd(':');
        var userInfo = authority.LastIndexOf('@');
        if (userInfo >= 0)
            authority = authority[(userInfo + 1)..];

        var path = (pathname ?? (pathStart >= 0 ? value[pathStart..] : string.Empty)).Trim().Trim('/');
        if (authority.Length == 0 || authority.Contains('{', StringComparison.Ordinal) || path.Contains('{', StringComparison.Ordinal))
            return null;

        var normalizedAuthority = authority.ToLowerInvariant();
        return path.Length == 0 ? normalizedAuthority : normalizedAuthority + Uri.EscapeDataString("/" + path);
    }
}
