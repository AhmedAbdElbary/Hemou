using System.Text;
using System.Text.RegularExpressions;

namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>
/// Canonical, repository-independent identity of a graph node. Two repositories contribute to the same node only
/// when they produce the same key, so keys merge only on explicit identity evidence (same contract identity, same
/// FQN, same configured alias). Formats:
/// <list type="bullet">
/// <item><c>service:{org}/{app}</c> (org and app lowercased)</item>
/// <item><c>endpoint:http:{org}/{app}:{METHOD} {route}</c> (path parameters normalized to <c>{}</c>)</item>
/// <item><c>endpoint:grpc:{package.Service}/{Method}</c></item>
/// <item><c>channel:{protocol}:{scope}/{address}</c> (scope = broker <c>host[:port][%2F{pathname|vhost}]</c> with only the host lowercased, or <c>default</c>)</item>
/// <item><c>event:{protocol}:{scope}/{address}#{MessageName}</c></item>
/// <item><c>schema:{namespace}/{Name}@{version}</c> (version <c>unversioned</c> when absent)</item>
/// <item><c>datastore:{engine}/{name}</c></item>
/// <item><c>unresolved:{kind}:{raw}</c> for dependencies whose target could not be identified</item>
/// </list>
/// Meaningful case (routes, addresses, message/schema names, versions) is preserved.
/// </summary>
public sealed partial record CanonicalNodeKey
{
    public const int MaxLength = 512;
    public const string UnversionedSchema = "unversioned";
    private const string UnresolvedPrefix = "unresolved:";

    private CanonicalNodeKey(string value, GraphNodeKind kind, bool isUnresolved)
    {
        Value = value;
        Kind = kind;
        IsUnresolved = isUnresolved;
    }

    public string Value { get; }
    public GraphNodeKind Kind { get; }
    public bool IsUnresolved { get; }

    /// <summary>Human-readable default name derived from the key (used when no assertion supplies one).</summary>
    public string DefaultDisplayName => DeriveDisplayName(Value, Kind, IsUnresolved);

    public static CanonicalNodeKey Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Canonical node key cannot be empty.", nameof(value));

        var trimmed = value.Trim();
        if (trimmed.Length > MaxLength)
            throw new ArgumentException($"Canonical node key cannot exceed {MaxLength} characters.", nameof(value));

        if (trimmed.Any(char.IsControl))
            throw new ArgumentException("Canonical node key cannot contain control characters.", nameof(value));

        var isUnresolved = trimmed.StartsWith(UnresolvedPrefix, StringComparison.Ordinal);
        var body = isUnresolved ? trimmed[UnresolvedPrefix.Length..] : trimmed;
        var separator = body.IndexOf(':');
        if (separator <= 0 || separator == body.Length - 1)
            throw new ArgumentException($"Canonical node key '{trimmed}' must be '<kind>:<identity>'.", nameof(value));

        var kind = ParseKindPrefix(body[..separator])
                   ?? throw new ArgumentException($"Canonical node key '{trimmed}' has an unknown kind prefix.", nameof(value));
        return new CanonicalNodeKey(trimmed, kind, isUnresolved);
    }

    public static CanonicalNodeKey Service(string organization, string application) =>
        Parse($"service:{Slug(organization, nameof(organization))}/{Slug(application, nameof(application))}");

    public static CanonicalNodeKey HttpEndpoint(CanonicalNodeKey service, string method, string route)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (service.Kind != GraphNodeKind.Service || service.IsUnresolved)
            throw new ArgumentException("HTTP endpoints must be owned by a resolved service key.", nameof(service));

        return Parse($"endpoint:http:{service.Value["service:".Length..]}:{NormalizeMethod(method)} {NormalizeRoute(route)}");
    }

    public static CanonicalNodeKey GrpcEndpoint(string fullServiceName, string method) =>
        Parse($"endpoint:grpc:{Required(fullServiceName, nameof(fullServiceName)).TrimStart('.')}/{Required(method, nameof(method))}");

    public static CanonicalNodeKey Channel(GraphProtocol protocol, string? scope, string address) =>
        Parse($"channel:{ProtocolName(protocol)}:{NormalizeScope(scope)}/{Required(address, nameof(address))}");

    public static CanonicalNodeKey Event(GraphProtocol protocol, string? scope, string address, string messageName) =>
        Parse($"event:{ProtocolName(protocol)}:{NormalizeScope(scope)}/{Required(address, nameof(address))}#{Required(messageName, nameof(messageName))}");

    public static CanonicalNodeKey Schema(string schemaNamespace, string name, string? version) =>
        Parse($"schema:{Required(schemaNamespace, nameof(schemaNamespace))}/{Required(name, nameof(name))}@{(string.IsNullOrWhiteSpace(version) ? UnversionedSchema : version.Trim())}");

    public static CanonicalNodeKey DataStore(string engine, string name) =>
        Parse($"datastore:{Slug(engine, nameof(engine))}/{Required(name, nameof(name))}");

    /// <summary>Key for a dependency target that could not be resolved; <paramref name="raw"/> is truncated to fit.</summary>
    public static CanonicalNodeKey Unresolved(GraphNodeKind kind, string raw)
    {
        var prefix = $"{UnresolvedPrefix}{KindPrefix(kind)}:";
        var normalized = WhitespaceRegex().Replace(Required(raw, nameof(raw)), " ");
        if (prefix.Length + normalized.Length > MaxLength)
            normalized = normalized[..(MaxLength - prefix.Length)];

        return Parse(prefix + normalized);
    }

    /// <summary>
    /// Normalizes an HTTP route: query/fragment removed, leading slash ensured, trailing slash dropped, and template
    /// (<c>{id}</c>, <c>${id}</c>, <c>:id</c>), numeric and GUID segments replaced by <c>{}</c>.
    /// </summary>
    public static string NormalizeRoute(string route)
    {
        var path = (route ?? string.Empty).Trim();
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0)
            path = path[..cut];

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeSegment);
        return "/" + string.Join('/', segments);
    }

    public override string ToString() => Value;

    private static string NormalizeSegment(string segment)
    {
        if (segment.Contains('{', StringComparison.Ordinal) ||
            segment.Contains('}', StringComparison.Ordinal) ||
            segment.StartsWith(':') ||
            segment.All(char.IsAsciiDigit) ||
            Guid.TryParse(segment, out _))
        {
            return "{}";
        }

        return segment;
    }

    private static string NormalizeMethod(string method)
    {
        var normalized = Required(method, nameof(method)).ToUpperInvariant();
        if (!normalized.All(char.IsAsciiLetterUpper))
            throw new ArgumentException($"HTTP method '{method}' is invalid.", nameof(method));

        return normalized;
    }

    private static string NormalizeScope(string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
            return "default";

        var trimmed = scope.Trim();
        var slash = trimmed.IndexOf('/');
        var encoded = trimmed.IndexOf("%2f", StringComparison.OrdinalIgnoreCase);
        var hostEnd = slash < 0 ? encoded : encoded < 0 ? slash : Math.Min(slash, encoded);
        return hostEnd < 0 ? trimmed.ToLowerInvariant() : trimmed[..hostEnd].ToLowerInvariant() + trimmed[hostEnd..];
    }

    private static string ProtocolName(GraphProtocol protocol) => protocol.ToString().ToLowerInvariant();

    private static string Required(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Canonical key component cannot be empty.", paramName);

        return value.Trim();
    }

    private static string Slug(string value, string paramName)
    {
        var lowered = Required(value, paramName).ToLowerInvariant();
        var builder = new StringBuilder(lowered.Length);
        foreach (var c in lowered)
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');

        var slug = builder.ToString().Trim('-');
        if (slug.Length == 0)
            throw new ArgumentException($"Canonical key component '{value}' has no usable characters.", paramName);

        return slug;
    }

    private static string KindPrefix(GraphNodeKind kind) => kind switch
    {
        GraphNodeKind.Service => "service",
        GraphNodeKind.Endpoint => "endpoint",
        GraphNodeKind.Channel => "channel",
        GraphNodeKind.EventMessage => "event",
        GraphNodeKind.Schema => "schema",
        GraphNodeKind.DataStore => "datastore",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static GraphNodeKind? ParseKindPrefix(string prefix) => prefix switch
    {
        "service" => GraphNodeKind.Service,
        "endpoint" => GraphNodeKind.Endpoint,
        "channel" => GraphNodeKind.Channel,
        "event" => GraphNodeKind.EventMessage,
        "schema" => GraphNodeKind.Schema,
        "datastore" => GraphNodeKind.DataStore,
        _ => null
    };

    private static string DeriveDisplayName(string value, GraphNodeKind kind, bool isUnresolved)
    {
        var body = isUnresolved ? value[UnresolvedPrefix.Length..] : value;
        body = body[(body.IndexOf(':') + 1)..];
        if (isUnresolved)
            return body;

        string? name = kind switch
        {
            GraphNodeKind.Service => body[(body.IndexOf('/') + 1)..],
            GraphNodeKind.Endpoint when body.StartsWith("http:", StringComparison.Ordinal) =>
                body.Split(':', 3) is { Length: 3 } parts ? parts[2] : null,
            GraphNodeKind.Endpoint when body.StartsWith("grpc:", StringComparison.Ordinal) => body["grpc:".Length..],
            GraphNodeKind.Channel => body[(body.IndexOf('/') + 1)..],
            GraphNodeKind.EventMessage => body[(body.LastIndexOf('#') + 1)..],
            GraphNodeKind.Schema => body[(body.LastIndexOf('/') + 1)..],
            GraphNodeKind.DataStore => body[(body.IndexOf('/') + 1)..],
            _ => null
        };

        return string.IsNullOrWhiteSpace(name) ? body : name;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
