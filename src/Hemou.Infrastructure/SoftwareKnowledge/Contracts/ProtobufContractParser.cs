extern alias ProtobufNetReflection;

using System.Text;
using System.Text.Json.Nodes;
using ProtobufNetReflection::Google.Protobuf.Reflection;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Parses <c>.proto</c> files with protobuf-net.Reflection. Imports are resolved only from the snapshot bundle via
/// <see cref="BundleProtoFileSystem"/>; well-known <c>google/protobuf/*</c> imports use protobuf-net's embedded
/// definitions. Emits one <see cref="ApiOperationKind.RpcMethod"/> per service method and one
/// <see cref="ApiOperationKind.MessageSchema"/> per message of the main file. Protobuf carries no auth metadata,
/// so effective auth is always unknown.
/// </summary>
public sealed class ProtobufContractParser : IApiContractParser
{
    private readonly IOptions<ApiContractParsingOptions> _options;

    public ProtobufContractParser(IOptions<ApiContractParsingOptions> options)
    {
        _options = options;
    }

    public ContractKind Kind => ContractKind.Protobuf;

    public Task<ApiContractParseResult> ParseAsync(
        ContractSnapshotBundle bundle,
        string relativePath,
        CancellationToken cancellationToken = default) =>
        ContractParseExecution.RunAsync(bundle, relativePath, _options.Value, r => Parse(relativePath, r), cancellationToken);

    private static ApiContractParseResult Parse(string relativePath, ImmutableSnapshotRefResolver resolver)
    {
        var mainFile = resolver.LoadMain(relativePath);
        var fileSystem = new BundleProtoFileSystem(resolver);
        var set = new FileDescriptorSet { FileSystem = fileSystem };
        set.AddImportPath(string.Empty);
        set.Add(
            mainFile.RelativePath,
            includeInOutput: true,
            new StringReader(Encoding.UTF8.GetString(mainFile.Content.Span).TrimStart('\uFEFF')));
        set.Process();

        if (fileSystem.Violation is not null)
            throw fileSystem.Violation;

        resolver.ThrowIfTimedOut();
        var error = set.GetErrors().FirstOrDefault(e => e.IsError);
        if (error is not null)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, error.ToString());

        var main = set.Files.FirstOrDefault(f => string.Equals(f.Name, mainFile.RelativePath, StringComparison.Ordinal))
                   ?? set.Files.FirstOrDefault();
        if (main is null)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, "Proto file produced no descriptor.");

        var messageSchemas = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var file in set.Files)
            CollectMessages(file.Package, file.MessageTypes, messageSchemas, resolver, 1);

        var operations = new List<ApiOperationDescriptor>();
        foreach (var service in main.Services)
        {
            var serviceName = Qualify(main.Package, service.Name);
            foreach (var method in service.Methods)
            {
                resolver.ThrowIfTimedOut();
                operations.Add(new ApiOperationDescriptor(
                    ApiOperationKind.RpcMethod,
                    $"{serviceName}/{method.Name}",
                    Direction(method),
                    $"/{serviceName}/{method.Name}",
                    $"rpc {method.Name}({method.InputType.TrimStart('.')}) returns ({method.OutputType.TrimStart('.')})",
                    RenderMessage(method.InputType, messageSchemas, resolver),
                    RenderMessage(method.OutputType, messageSchemas, resolver),
                    EffectiveAuthRequirement.Unknown));
            }
        }

        var mainMessages = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        CollectMessages(main.Package, main.MessageTypes, mainMessages, resolver, 1);
        foreach (var (name, schema) in mainMessages.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            resolver.ThrowIfTimedOut();
            resolver.CountExpandedNodes(ContractDocumentReader.CountNodes(schema));
            operations.Add(new ApiOperationDescriptor(
                ApiOperationKind.MessageSchema,
                $"message:{name}",
                null,
                name,
                $"message {name}",
                schema.ToJsonString(),
                null,
                EffectiveAuthRequirement.Unknown));
        }

        var definition = new ApiContractDefinition(
            ContractKind.Protobuf,
            new ContractVersion(string.IsNullOrWhiteSpace(main.Syntax) ? "proto2" : main.Syntax, null),
            string.IsNullOrWhiteSpace(main.Package) ? null : main.Package,
            [],
            operations);

        return ApiContractParseResult.Success(definition, resolver.ResolvedFiles);
    }

    private static void CollectMessages(
        string? scope,
        IEnumerable<DescriptorProto> messages,
        Dictionary<string, JsonObject> target,
        ImmutableSnapshotRefResolver resolver,
        int depth)
    {
        foreach (var message in messages)
        {
            resolver.ThrowIfTimedOut();
            resolver.EnsureDepth(depth);
            var name = Qualify(scope, message.Name);
            var properties = new JsonObject();
            foreach (var field in message.Fields)
            {
                var fieldSchema = new JsonObject
                {
                    ["type"] = string.IsNullOrEmpty(field.TypeName)
                        ? ScalarName(field.type)
                        : field.TypeName.TrimStart('.'),
                    ["number"] = field.Number
                };
                if (field.label == FieldDescriptorProto.Label.LabelRepeated)
                    fieldSchema["repeated"] = true;

                properties[field.Name] = fieldSchema;
            }

            target[name] = new JsonObject { ["type"] = "object", ["title"] = name, ["properties"] = properties };
            CollectMessages(name, message.NestedTypes, target, resolver, depth + 1);
        }
    }

    private static string? RenderMessage(string typeName, Dictionary<string, JsonObject> schemas, ImmutableSnapshotRefResolver resolver)
    {
        var name = typeName.TrimStart('.');
        if (!schemas.TryGetValue(name, out var schema))
            return new JsonObject { ["type"] = "object", ["title"] = name }.ToJsonString();

        resolver.CountExpandedNodes(ContractDocumentReader.CountNodes(schema));
        return schema.ToJsonString();
    }

    private static string Direction(MethodDescriptorProto method) => (method.ClientStreaming, method.ServerStreaming) switch
    {
        (true, true) => "bidi_streaming",
        (true, false) => "client_streaming",
        (false, true) => "server_streaming",
        _ => "unary"
    };

    private static string ScalarName(FieldDescriptorProto.Type type)
    {
        var name = type.ToString();
        return (name.StartsWith("Type", StringComparison.Ordinal) ? name[4..] : name).ToLowerInvariant();
    }

    private static string Qualify(string? scope, string name) =>
        string.IsNullOrWhiteSpace(scope) ? name : $"{scope}.{name}";
}
