using System.Text;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class ApiContractParserTests
{
    private static readonly IOptions<ApiContractParsingOptions> Options = Microsoft.Extensions.Options.Options.Create(new ApiContractParsingOptions());

    [Fact]
    public async Task OpenApi30_ParsesOperationsSchemesAndInlinesSiblingFileRef()
    {
        var result = await new OpenApiContractParser(Options).ParseAsync(LoadFixtures(), "openapi-3.0.yaml");

        Assert.True(result.IsSuccess, result.FailureReason);
        var definition = result.Definition!;
        Assert.Equal(ContractKind.OpenApi, definition.Kind);
        Assert.Equal("3.0.3", definition.Version.SpecVersion);
        Assert.Equal("1.2.0", definition.Version.DocumentVersion);
        Assert.Equal("Orders API", definition.Title);
        Assert.Contains(result.ResolvedFiles, f => f.RelativePath == "schemas/customer.yaml");

        var schemes = definition.SecuritySchemes.ToDictionary(s => s.Name);
        Assert.Equal(SecuritySchemeType.ApiKey, schemes["apiKeyAuth"].Type);
        Assert.Equal(SecuritySchemeType.HttpBasic, schemes["basicAuth"].Type);
        Assert.Equal(SecuritySchemeType.HttpBearer, schemes["bearerAuth"].Type);
        Assert.Equal(SecuritySchemeType.OAuth2, schemes["oauth"].Type);
        Assert.Equal(["orders.read", "orders.write"], schemes["oauth"].Scopes);
        Assert.Equal(SecuritySchemeType.OpenIdConnect, schemes["oidc"].Type);

        var ops = definition.Operations.ToDictionary(o => o.Identifier);
        Assert.Equal(["POST /orders", "health", "listOrders", "profile"], ops.Keys.Order(StringComparer.Ordinal));
        Assert.All(ops.Values, o => Assert.Equal(ApiOperationKind.HttpEndpoint, o.Kind));

        var list = ops["listOrders"];
        Assert.Equal("GET", list.MethodOrDirection);
        Assert.Equal("/orders", list.PathOrTopic);
        Assert.Equal("List orders", list.Summary);
        Assert.Contains("\"name\"", list.ResponseSchemaJson);
        Assert.Contains(ContractRefBundler.CircularRefMarker, list.ResponseSchemaJson, StringComparison.Ordinal);
        Assert.Equal("""{"kind":"requirements","alternatives":[[{"scheme":"bearerAuth","scopes":[]}]]}""", Auth(list));

        Assert.Contains("\"customer\"", ops["POST /orders"].RequestSchemaJson);
        Assert.Equal(
            """{"kind":"requirements","alternatives":[[{"scheme":"apiKeyAuth","scopes":[]},{"scheme":"oauth","scopes":["orders.write"]}],[{"scheme":"basicAuth","scopes":[]}]]}""",
            Auth(ops["POST /orders"]));

        Assert.Equal("""{"kind":"anonymous"}""", Auth(ops["health"]));

        var profile = ops["profile"].EffectiveAuth;
        Assert.Equal(AuthRequirementKind.Requirements, profile.Kind);
        Assert.True(profile.AllowsAnonymous);
        Assert.Equal(2, profile.Alternatives.Count);
    }

    [Fact]
    public async Task OpenApi31_ParsesJsonAndMissingSecurityIsUnknownNotAnonymous()
    {
        var result = await new OpenApiContractParser(Options).ParseAsync(LoadFixtures(), "openapi-3.1.json");

        Assert.True(result.IsSuccess, result.FailureReason);
        Assert.Equal("3.1.0", result.Definition!.Version.SpecVersion);
        Assert.Equal(SecuritySchemeType.MutualTls, Assert.Single(result.Definition.SecuritySchemes).Type);

        var ops = result.Definition.Operations.ToDictionary(o => o.Identifier);
        var get = ops["getPet"];
        Assert.Equal(AuthRequirementKind.Unknown, get.EffectiveAuth.Kind);
        Assert.False(get.EffectiveAuth.AllowsAnonymous);
        Assert.Equal("""{"kind":"unknown"}""", Auth(get));
        Assert.DoesNotContain("anonymous", Auth(get), StringComparison.Ordinal);
        Assert.Contains("\"null\"", get.ResponseSchemaJson);

        Assert.Equal("""{"kind":"requirements","alternatives":[[{"scheme":"mtls","scopes":[]}]]}""", Auth(ops["DELETE /pets/{id}"]));
    }

    [Fact]
    public async Task OpenApi_CircularExternalRefsAreMarkedWithoutInfiniteExpansion()
    {
        var bundle = Bundle(
            ("api.yaml", """
                openapi: 3.0.3
                info: { title: Loop, version: '1' }
                paths:
                  /nodes:
                    get:
                      operationId: nodes
                      responses:
                        '200':
                          description: ok
                          content:
                            application/json:
                              schema:
                                $ref: 'a.yaml#/A'
                """),
            ("a.yaml", "A:\n  type: object\n  properties:\n    b:\n      $ref: 'b.yaml#/B'\n"),
            ("b.yaml", "B:\n  type: object\n  properties:\n    a:\n      $ref: 'a.yaml#/A'\n"));

        var result = await new OpenApiContractParser(Options).ParseAsync(bundle, "api.yaml");

        Assert.True(result.IsSuccess, result.FailureReason);
        Assert.Contains(ContractRefBundler.CircularRefMarker, Assert.Single(result.Definition!.Operations).ResponseSchemaJson, StringComparison.Ordinal);
        Assert.Equal(["a.yaml", "api.yaml", "b.yaml"], result.ResolvedFiles.Select(f => f.RelativePath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task OpenApi_SwaggerIsUnsupportedAndMalformedOrDuplicateIsMalformed()
    {
        var parser = new OpenApiContractParser(Options);
        var bundle = Bundle(
            ("broken.yaml", "openapi: 3.0.3\ninfo: [unterminated\n"),
            ("dupe.yaml", """
                openapi: 3.0.3
                info: { title: Dupe, version: '1' }
                paths:
                  /a:
                    get: { operationId: same, responses: { '200': { description: ok } } }
                  /b:
                    get: { operationId: same, responses: { '200': { description: ok } } }
                """));

        var swagger = await parser.ParseAsync(LoadFixtures(), "swagger-2.0.yaml");
        var broken = await parser.ParseAsync(bundle, "broken.yaml");
        var dupe = await parser.ParseAsync(bundle, "dupe.yaml");

        Assert.Equal(ApiContractParseFailureKind.Unsupported, swagger.FailureKind);
        Assert.Equal(ApiContractParseFailureKind.Malformed, broken.FailureKind);
        Assert.Equal(ApiContractParseFailureKind.Malformed, dupe.FailureKind);
    }

    [Fact]
    public async Task OpenApi_SampleOrderApi_ParsesWithQuotedOAuthScope()
    {
        var root = Path.Combine(SamplesRoot(), "order-service", "contracts");
        var bundle = Bundle(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)))
            .ToArray());

        var result = await new OpenApiContractParser(Options).ParseAsync(bundle, "order-api.yaml");

        Assert.True(result.IsSuccess, result.FailureReason);
        Assert.Contains(result.Definition!.Operations, o => o.Identifier == "createOrder");
    }

    [Fact]
    public async Task AsyncApi26_MapsPublishSubscribeAndServerSecurity()
    {
        var result = await new AsyncApiContractParser(Options).ParseAsync(LoadFixtures(), "asyncapi-2.6.yaml");

        Assert.True(result.IsSuccess, result.FailureReason);
        var definition = result.Definition!;
        Assert.Equal(ContractKind.AsyncApi, definition.Kind);
        Assert.Equal("2.6.0", definition.Version.SpecVersion);
        Assert.Equal(SecuritySchemeType.Sasl, Assert.Single(definition.SecuritySchemes).Type);

        var ops = definition.Operations.ToDictionary(o => o.Identifier);
        var send = ops["onOrderCreated"];
        Assert.Equal(ApiOperationKind.AsyncChannel, send.Kind);
        Assert.Equal("send", send.MethodOrDirection);
        Assert.Equal("orders/created", send.PathOrTopic);
        Assert.Contains("orderId", send.RequestSchemaJson);
        Assert.Equal("""{"kind":"requirements","alternatives":[[{"scheme":"saslScram","scopes":[]}]]}""", Auth(send));

        var receive = ops["receive orders/created"];
        Assert.Equal("receive", receive.MethodOrDirection);
        Assert.Contains("command", receive.RequestSchemaJson);

        var message = ops["message:OrderCreated"];
        Assert.Equal(ApiOperationKind.MessageSchema, message.Kind);
        Assert.Equal(AuthRequirementKind.Unknown, message.EffectiveAuth.Kind);
    }

    [Fact]
    public async Task AsyncApi30_MapsSendReceiveOperationsAndChannelMessages()
    {
        var result = await new AsyncApiContractParser(Options).ParseAsync(LoadFixtures(), "asyncapi-3.0.yaml");

        Assert.True(result.IsSuccess, result.FailureReason);
        Assert.Equal("3.0.0", result.Definition!.Version.SpecVersion);
        Assert.Equal(SecuritySchemeType.UserPassword, Assert.Single(result.Definition.SecuritySchemes).Type);

        var ops = result.Definition.Operations.ToDictionary(o => o.Identifier);
        var send = ops["publishShipment"];
        Assert.Equal("send", send.MethodOrDirection);
        Assert.Equal("shipments.created", send.PathOrTopic);
        Assert.Contains("shipmentId", send.RequestSchemaJson);
        Assert.Equal("""{"kind":"requirements","alternatives":[[{"scheme":"userPass","scopes":[]}]]}""", Auth(send));

        var receive = ops["consumeShipment"];
        Assert.Equal("receive", receive.MethodOrDirection);
        Assert.Equal(AuthRequirementKind.Unknown, receive.EffectiveAuth.Kind);

        Assert.Equal(ApiOperationKind.MessageSchema, ops["message:ShipmentCreated"].Kind);
    }

    [Fact]
    public async Task Protobuf_ResolvesImportFromBundleAndEmitsRpcAndMessageEntries()
    {
        var result = await new ProtobufContractParser(Options).ParseAsync(LoadFixtures(), "protos/orders.proto");

        Assert.True(result.IsSuccess, result.FailureReason);
        var definition = result.Definition!;
        Assert.Equal(ContractKind.Protobuf, definition.Kind);
        Assert.Equal("proto3", definition.Version.SpecVersion);
        Assert.Equal("shop.orders", definition.Title);
        Assert.Contains(result.ResolvedFiles, f => f.RelativePath == "protos/common.proto");

        var ops = definition.Operations.ToDictionary(o => o.Identifier);
        var get = ops["shop.orders.OrderService/GetOrder"];
        Assert.Equal(ApiOperationKind.RpcMethod, get.Kind);
        Assert.Equal("unary", get.MethodOrDirection);
        Assert.Equal("/shop.orders.OrderService/GetOrder", get.PathOrTopic);
        Assert.Contains("total_cents", get.ResponseSchemaJson);
        Assert.Equal("""{"kind":"unknown"}""", Auth(get));
        Assert.Equal("server_streaming", ops["shop.orders.OrderService/StreamOrders"].MethodOrDirection);
        Assert.Equal(ApiOperationKind.MessageSchema, ops["message:shop.orders.GetOrderRequest"].Kind);
        Assert.DoesNotContain("message:shop.common.Order", ops.Keys);
    }

    [Fact]
    public async Task Protobuf_MissingImportIsMalformed()
    {
        var bundle = Bundle(("a.proto", "syntax = \"proto3\";\nimport \"missing.proto\";\nmessage A { Missing m = 1; }\n"));

        var result = await new ProtobufContractParser(Options).ParseAsync(bundle, "a.proto");

        Assert.False(result.IsSuccess);
        Assert.Equal(ApiContractParseFailureKind.Malformed, result.FailureKind);
    }

    private static string Auth(ApiOperationDescriptor operation) =>
        ApiContractJsonSerializer.SerializeAuth(operation.EffectiveAuth);

    private static ContractSnapshotBundle Bundle(params (string Path, string Content)[] files) =>
        new(Guid.NewGuid(), "abc123", files.Select(f =>
            new ContractSnapshotFile(f.Path, "hash-" + f.Path, Encoding.UTF8.GetBytes(f.Content.Replace("\r\n", "\n")))));

    private static ContractSnapshotBundle LoadFixtures()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ApiContracts");
        return Bundle(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)))
            .ToArray());
    }

    private static string SamplesRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "samples", "repos");
            if (Directory.Exists(candidate))
                return candidate;
        }

        throw new DirectoryNotFoundException("samples/repos not found above the test output directory.");
    }
}
