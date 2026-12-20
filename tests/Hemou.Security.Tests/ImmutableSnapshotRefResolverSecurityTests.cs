using System.Net;
using System.Net.Sockets;
using System.Text;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Security.Tests;

public sealed class ImmutableSnapshotRefResolverSecurityTests
{
    [Theory]
    [InlineData("/etc/passwd", ContractResolutionFailure.AbsolutePath)]
    [InlineData("\\windows\\win.ini", ContractResolutionFailure.AbsolutePath)]
    [InlineData("C:\\secrets\\spec.yaml", ContractResolutionFailure.AbsolutePath)]
    [InlineData("C:/secrets/spec.yaml", ContractResolutionFailure.AbsolutePath)]
    [InlineData("http://127.0.0.1/spec.yaml", ContractResolutionFailure.UriScheme)]
    [InlineData("https://example.test/spec.yaml", ContractResolutionFailure.UriScheme)]
    [InlineData("file:spec.yaml", ContractResolutionFailure.UriScheme)]
    [InlineData("ftp:spec.yaml", ContractResolutionFailure.UriScheme)]
    [InlineData("data:text/plain;base64,QQ==", ContractResolutionFailure.UriScheme)]
    [InlineData("git+ssh:repo", ContractResolutionFailure.UriScheme)]
    [InlineData("\\\\server\\share\\spec.yaml", ContractResolutionFailure.NetworkPath)]
    [InlineData("//server/share/spec.yaml", ContractResolutionFailure.NetworkPath)]
    [InlineData("../outside.yaml", ContractResolutionFailure.PathTraversal)]
    [InlineData("specs/../../outside.yaml", ContractResolutionFailure.PathTraversal)]
    [InlineData("%2e%2e/outside.yaml", ContractResolutionFailure.PathTraversal)]
    [InlineData("%2Fetc%2Fpasswd", ContractResolutionFailure.AbsolutePath)]
    [InlineData("spec\0.yaml", ContractResolutionFailure.InvalidCharacters)]
    [InlineData("spec\n.yaml", ContractResolutionFailure.InvalidCharacters)]
    [InlineData("linked.yaml", ContractResolutionFailure.SymbolicLink)]
    [InlineData("linked-dir/inner.yaml", ContractResolutionFailure.SymbolicLink)]
    public void ResolvePath_RejectsUnsafeReferences(string reference, ContractResolutionFailure expected)
    {
        var bundle = BundleWithLinks(
            ("api.yaml", "openapi: 3.0.3\n", false),
            ("linked.yaml", "A: {}\n", true),
            ("linked-dir", string.Empty, true),
            ("linked-dir/inner.yaml", "A: {}\n", false));
        using var resolver = new ImmutableSnapshotRefResolver(bundle, new ApiContractParsingOptions());

        var ex = Assert.Throws<ContractResolutionException>(() => resolver.Load(resolver.ResolvePath("api.yaml", reference)));

        Assert.Equal(expected, ex.Failure);
    }

    [Fact]
    public void ResolvePath_AllowsInBundleRelativeAndInDocumentReferences()
    {
        var bundle = Bundle(("specs/api.yaml", "x: 1\n"), ("specs/common/a.yaml", "A: {}\n"), ("shared.yaml", "B: {}\n"));
        using var resolver = new ImmutableSnapshotRefResolver(bundle, new ApiContractParsingOptions());

        Assert.Equal("specs/common/a.yaml", resolver.ResolvePath("specs/api.yaml", "common/a.yaml"));
        Assert.Equal("specs/common/a.yaml", resolver.ResolvePath("specs/api.yaml", "./common/./a.yaml"));
        Assert.Equal("shared.yaml", resolver.ResolvePath("specs/api.yaml", "../shared.yaml"));
    }

    [Fact]
    public async Task Parsers_NeverConnectToNetworkReferences()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var options = Options.Create(new ApiContractParsingOptions());
        var bundle = Bundle(
            ("openapi.yaml", $$"""
                openapi: 3.0.3
                info: { title: Net, version: '1' }
                paths:
                  /a:
                    get:
                      responses:
                        '200':
                          description: ok
                          content:
                            application/json:
                              schema:
                                $ref: 'http://127.0.0.1:{{port}}/schema.yaml#/A'
                """),
            ("asyncapi.yaml", $$"""
                asyncapi: 2.6.0
                info: { title: Net, version: '1' }
                channels:
                  c:
                    subscribe:
                      message:
                        $ref: 'http://127.0.0.1:{{port}}/messages.yaml#/M'
                """),
            ("net.proto", $"syntax = \"proto3\";\nimport \"http://127.0.0.1:{port}/x.proto\";\nmessage A {{ string id = 1; }}\n"));

        var results = new[]
        {
            await new OpenApiContractParser(options).ParseAsync(bundle, "openapi.yaml"),
            await new AsyncApiContractParser(options).ParseAsync(bundle, "asyncapi.yaml"),
            await new ProtobufContractParser(options).ParseAsync(bundle, "net.proto"),
        };
        await Task.Delay(200);

        Assert.All(results, r => Assert.Equal(ApiContractParseFailureKind.SecurityViolation, r.FailureKind));
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task Parsers_NeverReadFilesOutsideTheBundle()
    {
        var sandbox = Path.Combine(AppContext.BaseDirectory, "contract-sandbox-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(sandbox, "repo"));
        var sentinel = Path.Combine(sandbox, "sentinel.yaml");
        await File.WriteAllTextAsync(sentinel, "A:\n  type: string\n");
        await File.WriteAllTextAsync(Path.Combine(sandbox, "repo", "sibling.yaml"), "A:\n  type: string\n");
        try
        {
            await using var exclusiveLock = new FileStream(sentinel, FileMode.Open, FileAccess.Read, FileShare.None);
            var options = Options.Create(new ApiContractParsingOptions());
            var parser = new OpenApiContractParser(options);
            var traversal = Bundle(("api.yaml", Spec("../sentinel.yaml#/A")));
            var absolute = Bundle(("api.yaml", Spec(sentinel.Replace('\\', '/') + "#/A")));
            var notInBundle = Bundle(("api.yaml", Spec("sibling.yaml#/A")));
            var proto = Bundle(("a.proto", "syntax = \"proto3\";\nimport \"../sentinel.proto\";\nmessage A { string id = 1; }\n"));
                        var absoluteProto = Bundle(("a.proto", $"syntax = \"proto3\";\nimport \"{sentinel.Replace('\\', '/')}\";\nmessage A {{ string id = 1; }}\n"));

            Assert.Equal(ApiContractParseFailureKind.SecurityViolation, (await parser.ParseAsync(traversal, "api.yaml")).FailureKind);
            Assert.Equal(ApiContractParseFailureKind.SecurityViolation, (await parser.ParseAsync(absolute, "api.yaml")).FailureKind);
            Assert.Equal(ApiContractParseFailureKind.Malformed, (await parser.ParseAsync(notInBundle, "api.yaml")).FailureKind);
            foreach (var protoBundle in new[] { proto, absoluteProto })
            {
                // protobuf-net rejects some escaping imports itself (Malformed) before consulting the bundle file system.
                var protoResult = await new ProtobufContractParser(options).ParseAsync(protoBundle, "a.proto");
                Assert.Contains(protoResult.FailureKind, new ApiContractParseFailureKind?[] { ApiContractParseFailureKind.SecurityViolation, ApiContractParseFailureKind.Malformed });
            }
        }
        finally
        {
            Directory.Delete(sandbox, recursive: true);
        }
    }

    [Fact]
    public async Task Parsers_EnforceReferencedFileCountAndByteCaps()
    {
        var bundle = Bundle(
            ("api.yaml", Spec("a.yaml#/A", "b.yaml#/A", "c.yaml#/A")),
            ("a.yaml", "A: { type: string }\n"),
            ("b.yaml", "A: { type: string }\n"),
            ("c.yaml", "A: { type: string, description: '" + new string('x', 400) + "' }\n"));

        var fileCount = await Parse(bundle, new ApiContractParsingOptions { MaxReferencedFiles = 2 });
        var totalBytes = await Parse(bundle, new ApiContractParsingOptions { MaxSpecFileBytes = 1000, MaxTotalReferencedBytes = 1000 });
        var fileBytes = await Parse(bundle, new ApiContractParsingOptions { MaxSpecFileBytes = 200 });

        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, fileCount.FailureKind);
        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, totalBytes.FailureKind);
        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, fileBytes.FailureKind);
        Assert.True((await Parse(bundle, new ApiContractParsingOptions())).IsSuccess);
    }

    [Fact]
    public async Task Parsers_EnforceExpandedNodeCapAgainstYamlAliasAndRefFanOutBombs()
    {
        var aliasBomb = new StringBuilder("openapi: 3.0.3\ninfo: { title: Bomb, version: '1' }\npaths: {}\nx-bomb:\n  l0: &l0 [a, a, a, a, a, a, a, a, a, a]\n");
        for (var i = 1; i <= 8; i++)
            aliasBomb.Append($"  l{i}: &l{i} [*l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}, *l{i - 1}]\n");

        var fanOut = new StringBuilder("L0: { type: string }\n");
        for (var i = 1; i <= 12; i++)
            fanOut.Append($"L{i}: {{ type: object, properties: {{ a: {{ $ref: '#/L{i - 1}' }}, b: {{ $ref: '#/L{i - 1}' }}, c: {{ $ref: '#/L{i - 1}' }} }} }}\n");

        var bundle = Bundle(("alias.yaml", aliasBomb.ToString()), ("fanout.yaml", Spec("defs.yaml#/L12")), ("defs.yaml", fanOut.ToString()));
        var options = new ApiContractParsingOptions { MaxExpandedNodes = 10_000, MaxSchemaDepth = 64 };

        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, (await Parse(bundle, options, "alias.yaml")).FailureKind);
        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, (await Parse(bundle, options, "fanout.yaml")).FailureKind);
    }

    [Fact]
    public async Task Parsers_EnforceSchemaDepthCap()
    {
        var bundle = Bundle(
            ("api.yaml", Spec("d1.yaml#/A")),
            ("d1.yaml", "A: { type: object, properties: { n: { $ref: 'd2.yaml#/A' } } }\n"),
            ("d2.yaml", "A: { type: object, properties: { n: { $ref: 'd3.yaml#/A' } } }\n"),
            ("d3.yaml", "A: { type: object, properties: { n: { $ref: 'd4.yaml#/A' } } }\n"),
            ("d4.yaml", "A: { type: string }\n"));

        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, (await Parse(bundle, new ApiContractParsingOptions { MaxSchemaDepth = 2 })).FailureKind);
        Assert.True((await Parse(bundle, new ApiContractParsingOptions { MaxSchemaDepth = 32 })).IsSuccess);
    }

    [Fact]
    public async Task Resolver_EnforcesParseTimeout()
    {
        var bundle = Bundle(("api.yaml", "x: 1\n"));
        using var resolver = new ImmutableSnapshotRefResolver(bundle, new ApiContractParsingOptions { ParseTimeoutSeconds = 1 });

        await Task.Delay(TimeSpan.FromMilliseconds(1500));

        var ex = Assert.Throws<ContractResolutionException>(() => resolver.LoadMain("api.yaml"));
        Assert.Equal(ContractResolutionFailure.Timeout, ex.Failure);
        Assert.True(resolver.Token.IsCancellationRequested);
    }

    private static Task<ApiContractParseResult> Parse(
        ContractSnapshotBundle bundle,
        ApiContractParsingOptions options,
        string path = "api.yaml") =>
        new OpenApiContractParser(Options.Create(options)).ParseAsync(bundle, path);

    private static string Spec(params string[] refs)
    {
        var builder = new StringBuilder("openapi: 3.0.3\ninfo: { title: Caps, version: '1' }\npaths:\n");
        for (var i = 0; i < refs.Length; i++)
        {
            builder.Append($"  /r{i}:\n    get:\n      responses:\n        '200':\n          description: ok\n");
            builder.Append($"          content:\n            application/json:\n              schema:\n                $ref: '{refs[i]}'\n");
        }

        return builder.ToString();
    }

    private static ContractSnapshotBundle Bundle(params (string Path, string Content)[] files) =>
        BundleWithLinks(files.Select(f => (f.Path, f.Content, false)).ToArray());

    private static ContractSnapshotBundle BundleWithLinks(params (string Path, string Content, bool IsSymbolicLink)[] files) =>
        new(Guid.NewGuid(), "abc123", files.Select(f =>
            new ContractSnapshotFile(f.Path, "hash-" + f.Path, Encoding.UTF8.GetBytes(f.Content.Replace("\r\n", "\n")), f.IsSymbolicLink)));
}
