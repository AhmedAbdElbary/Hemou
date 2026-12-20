using System.Text;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Security.Tests;

public sealed class ContractParserResourceBoundsSecurityTests
{
    [Theory]
    [InlineData("openapi")]
    [InlineData("asyncapi")]
    public async Task YamlBillionLaughs_IsRejectedBeforeExpansion(string kind)
    {
        // 30 levels x 10 aliases would expand to 10^30 nodes (far beyond long.MaxValue).
        var header = kind == "openapi"
            ? "openapi: 3.0.3\ninfo: { title: Bomb, version: '1' }\npaths: {}\n"
            : "asyncapi: 2.6.0\ninfo: { title: Bomb, version: '1' }\nchannels: {}\n";
        var yaml = new StringBuilder(header).Append("x-bomb:\n  l0: &l0 [lol, lol, lol, lol, lol, lol, lol, lol, lol, lol]\n");
        for (var i = 1; i <= 30; i++)
        {
            var alias = $"*l{i - 1}";
            yaml.Append($"  l{i}: &l{i} [{string.Join(", ", Enumerable.Repeat(alias, 10))}]\n");
        }

        var bundle = Bundle(("spec.yaml", yaml.ToString()));

        var result = await Parser(kind, new ApiContractParsingOptions()).ParseAsync(bundle, "spec.yaml");

        Assert.False(result.IsSuccess);
        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, result.FailureKind);
    }

    [Fact]
    public async Task ProtobufNestedMessagesBeyondMaxSchemaDepth_AreRejected()
    {
        var bundle = Bundle(("deep.proto", NestedProto(40)), ("shallow.proto", NestedProto(5)));
        var parser = new ProtobufContractParser(Options.Create(new ApiContractParsingOptions { MaxSchemaDepth = 32 }));

        var deep = await parser.ParseAsync(bundle, "deep.proto");
        var shallow = await parser.ParseAsync(bundle, "shallow.proto");

        Assert.Equal(ApiContractParseFailureKind.LimitExceeded, deep.FailureKind);
        Assert.True(shallow.IsSuccess, shallow.FailureReason);
    }

    [Theory]
    [InlineData("openapi")]
    [InlineData("asyncapi")]
    [InlineData("protobuf")]
    public async Task PreCancelledToken_AbortsParsing(string kind)
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Parser(kind, new ApiContractParsingOptions()).ParseAsync(ValidBundle(kind), SpecPath(kind), cts.Token));
    }

    [Theory]
    [InlineData("openapi")]
    [InlineData("asyncapi")]
    [InlineData("protobuf")]
    public async Task ElapsedParseTimeout_ReturnsTimeoutFailure(string kind)
    {
        var result = await Parser(kind, new ApiContractParsingOptions { ParseTimeoutSeconds = 0 })
            .ParseAsync(ValidBundle(kind), SpecPath(kind));

        Assert.False(result.IsSuccess);
        Assert.Equal(ApiContractParseFailureKind.Timeout, result.FailureKind);
        var baseline = await Parser(kind, new ApiContractParsingOptions()).ParseAsync(ValidBundle(kind), SpecPath(kind));
        Assert.True(baseline.IsSuccess, baseline.FailureReason);
    }

    private static IApiContractParser Parser(string kind, ApiContractParsingOptions options) => kind switch
    {
        "openapi" => new OpenApiContractParser(Options.Create(options)),
        "asyncapi" => new AsyncApiContractParser(Options.Create(options)),
        _ => new ProtobufContractParser(Options.Create(options))
    };

    private static ContractSnapshotBundle ValidBundle(string kind) => kind switch
    {
        "openapi" => Bundle(("spec.yaml", "openapi: 3.0.3\ninfo: { title: Ok, version: '1' }\npaths:\n  /a:\n    get:\n      responses:\n        '200': { description: ok }\n")),
        "asyncapi" => Bundle(("spec.yaml", "asyncapi: 2.6.0\ninfo: { title: Ok, version: '1' }\nchannels:\n  orders:\n    subscribe:\n      message: { payload: { type: string } }\n")),
        _ => Bundle(("spec.proto", NestedProto(2)))
    };

    private static string SpecPath(string kind) => kind == "protobuf" ? "spec.proto" : "spec.yaml";

    private static string NestedProto(int depth)
    {
        var proto = new StringBuilder("syntax = \"proto3\";\npackage deep;\n");
        for (var i = 0; i < depth; i++)
            proto.Append($"message M{i} {{ string id = 1;\n");
        proto.Append(new string('}', depth)).Append('\n');
        proto.Append("service S { rpc Get (M0) returns (M0); }\n");
        return proto.ToString();
    }

    private static ContractSnapshotBundle Bundle(params (string Path, string Content)[] files) =>
        new(Guid.NewGuid(), "abc123", files.Select(f =>
            new ContractSnapshotFile(f.Path, "hash-" + f.Path, Encoding.UTF8.GetBytes(f.Content), false)));
}
