using System.Text.Json.Nodes;
using ByteBard.AsyncAPI.Readers;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Parses AsyncAPI 2.x (publish/subscribe) and 3.x (send/receive operations) contracts. The document is validated
/// with ByteBard.AsyncAPI.NET after external refs are inlined from the snapshot bundle; the reader resolves
/// internal references only and its external loader always refuses.
/// </summary>
public sealed class AsyncApiContractParser : IApiContractParser
{
    private readonly IOptions<ApiContractParsingOptions> _options;

    public AsyncApiContractParser(IOptions<ApiContractParsingOptions> options)
    {
        _options = options;
    }

    public ContractKind Kind => ContractKind.AsyncApi;

    public Task<ApiContractParseResult> ParseAsync(
        ContractSnapshotBundle bundle,
        string relativePath,
        CancellationToken cancellationToken = default) =>
        ContractParseExecution.RunAsync(bundle, relativePath, _options.Value, r => Parse(relativePath, r), cancellationToken);

    private static ApiContractParseResult Parse(string relativePath, ImmutableSnapshotRefResolver resolver)
    {
        var mainFile = resolver.LoadMain(relativePath);
        if (ContractDocumentReader.Read(mainFile, resolver) is not JsonObject raw)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, "AsyncAPI root must be an object.");

        var specVersion = ContractSecurityReader.GetString(raw, "asyncapi");
        var isV2 = specVersion?.StartsWith("2.", StringComparison.Ordinal) == true;
        var isV3 = specVersion?.StartsWith("3.", StringComparison.Ordinal) == true;
        if (specVersion is null || !(isV2 || isV3))
        {
            return ApiContractParseResult.Failure(
                ApiContractParseFailureKind.Unsupported,
                $"AsyncAPI version '{specVersion}' is not supported (2.x and 3.x only).");
        }

        if (ContractRefBundler.Bundle(mainFile.RelativePath, raw, resolver) is not JsonObject bundled)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, "AsyncAPI root must be an object.");

        var reader = new AsyncApiStringReader(new AsyncApiReaderSettings
        {
            ReferenceResolution = ReferenceResolutionSetting.ResolveInternalReferences,
            ExternalReferenceLoader = new DenyingAsyncApiStreamLoader()
        });
        var document = reader.Read(bundled.ToJsonString(), out var diagnostic);
        resolver.ThrowIfTimedOut();
        if (document is null || diagnostic.Errors.Count > 0)
        {
            var reason = diagnostic.Errors.FirstOrDefault()?.ToString() ?? "AsyncAPI document could not be read.";
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, reason);
        }

        var serverSecurity = ReadServerSecurity(bundled, isV3, resolver);
        var operations = isV3
            ? ReadV3Operations(bundled, serverSecurity, resolver)
            : ReadV2Operations(bundled, serverSecurity, resolver);
        AddMessageSchemas(bundled, isV3, operations, resolver);

        var info = bundled["info"] as JsonObject;
        var definition = new ApiContractDefinition(
            ContractKind.AsyncApi,
            new ContractVersion(specVersion, ContractSecurityReader.GetString(info, "version")),
            ContractSecurityReader.GetString(info, "title"),
            ContractSecurityReader.ReadSchemes(bundled["components"]?["securitySchemes"] as JsonObject),
            operations);

        return ApiContractParseResult.Success(definition, resolver.ResolvedFiles);
    }

    /// <summary>
    /// Server-level security applies only when every declared server declares it; the alternatives of all servers
    /// are OR-combined. Otherwise the inherited requirement is unknown.
    /// </summary>
    private static List<AuthRequirementAlternative>? ReadServerSecurity(JsonObject bundled, bool isV3, ImmutableSnapshotRefResolver resolver)
    {
        if (bundled["servers"] is not JsonObject servers || servers.Count == 0)
            return null;

        var alternatives = new List<AuthRequirementAlternative>();
        foreach (var (_, serverNode) in servers)
        {
            resolver.ThrowIfTimedOut();
            if (ContractRefBundler.Dereference(serverNode, bundled, resolver) is not JsonObject server || !server.ContainsKey("security"))
                return null;

            alternatives.AddRange(ReadSecurity(server["security"], isV3, bundled, resolver)!);
        }

        return alternatives;
    }

    private static List<ApiOperationDescriptor> ReadV2Operations(
        JsonObject bundled,
        List<AuthRequirementAlternative>? serverSecurity,
        ImmutableSnapshotRefResolver resolver)
    {
        var operations = new List<ApiOperationDescriptor>();
        if (bundled["channels"] is not JsonObject channels)
            return operations;

        foreach (var (channelName, channelNode) in channels)
        {
            resolver.ThrowIfTimedOut();
            if (ContractRefBundler.Dereference(channelNode, bundled, resolver) is not JsonObject channel)
                continue;

            foreach (var (verb, direction) in new[] { ("subscribe", "send"), ("publish", "receive") })
            {
                resolver.ThrowIfTimedOut();
                if (ContractRefBundler.Dereference(channel[verb], bundled, resolver) is not JsonObject operation)
                    continue;

                var operationId = ContractSecurityReader.GetString(operation, "operationId");
                var message = ContractRefBundler.Dereference(operation["message"], bundled, resolver);
                operations.Add(new ApiOperationDescriptor(
                    ApiOperationKind.AsyncChannel,
                    string.IsNullOrWhiteSpace(operationId) ? $"{direction} {channelName}" : operationId,
                    direction,
                    channelName,
                    ContractSecurityReader.GetString(operation, "summary") ?? ContractSecurityReader.GetString(operation, "description"),
                    ContractSchemaRenderer.Render(PayloadOf(message, bundled, resolver), bundled, resolver),
                    null,
                    EffectiveAuthRequirement.Resolve(
                        ReadSecurity(operation["security"], false, bundled, resolver, operation.ContainsKey("security")),
                        serverSecurity)));
            }
        }

        return operations;
    }

    private static List<ApiOperationDescriptor> ReadV3Operations(
        JsonObject bundled,
        List<AuthRequirementAlternative>? serverSecurity,
        ImmutableSnapshotRefResolver resolver)
    {
        var operations = new List<ApiOperationDescriptor>();
        if (bundled["operations"] is not JsonObject rawOperations)
            return operations;

        foreach (var (operationId, operationNode) in rawOperations)
        {
            resolver.ThrowIfTimedOut();
            if (ContractRefBundler.Dereference(operationNode, bundled, resolver) is not JsonObject operation)
                continue;

            var channelRef = ContractSecurityReader.GetString(operation["channel"] as JsonObject, "$ref");
            var channel = ContractRefBundler.Dereference(operation["channel"], bundled, resolver) as JsonObject;
            var channelName = channelRef is null ? null : channelRef[(channelRef.LastIndexOf('/') + 1)..];
            var address = ContractSecurityReader.GetString(channel, "address") ?? channelName;

            var messages = operation["messages"] as JsonArray is { Count: > 0 } explicitMessages
                ? explicitMessages.Select(m => ContractRefBundler.Dereference(m, bundled, resolver))
                : (channel?["messages"] as JsonObject)?.Select(p => ContractRefBundler.Dereference(p.Value, bundled, resolver)) ?? [];
            var reply = ContractRefBundler.Dereference(operation["reply"], bundled, resolver) as JsonObject;
            var replyMessages = (reply?["messages"] as JsonArray)?.Select(m => ContractRefBundler.Dereference(m, bundled, resolver)) ?? [];

            operations.Add(new ApiOperationDescriptor(
                ApiOperationKind.AsyncChannel,
                operationId,
                ContractSecurityReader.GetString(operation, "action"),
                address,
                ContractSecurityReader.GetString(operation, "summary") ?? ContractSecurityReader.GetString(operation, "description"),
                ContractSchemaRenderer.Render(CombinePayloads(messages, bundled, resolver), bundled, resolver),
                ContractSchemaRenderer.Render(CombinePayloads(replyMessages, bundled, resolver), bundled, resolver),
                EffectiveAuthRequirement.Resolve(
                    ReadSecurity(operation["security"], true, bundled, resolver, operation.ContainsKey("security")),
                    serverSecurity)));
        }

        return operations;
    }

    private static void AddMessageSchemas(
        JsonObject bundled,
        bool isV3,
        List<ApiOperationDescriptor> operations,
        ImmutableSnapshotRefResolver resolver)
    {
        var identifiers = operations.Select(o => o.Identifier).ToHashSet(StringComparer.Ordinal);
        var candidates = new List<(string Name, JsonNode? Node)>();
        if (bundled["components"]?["messages"] is JsonObject componentMessages)
            candidates.AddRange(componentMessages.Select(p => (p.Key, p.Value)));

        if (isV3 && bundled["channels"] is JsonObject channels)
        {
            foreach (var (_, channelNode) in channels)
            {
                resolver.ThrowIfTimedOut();
                if (ContractRefBundler.Dereference(channelNode, bundled, resolver)?["messages"] is JsonObject channelMessages)
                    candidates.AddRange(channelMessages.Where(p => !IsRef(p.Value)).Select(p => (p.Key, p.Value)));
            }
        }

        foreach (var (name, node) in candidates)
        {
            resolver.ThrowIfTimedOut();
            var identifier = $"message:{name}";
            if (ContractRefBundler.Dereference(node, bundled, resolver) is not JsonObject message || !identifiers.Add(identifier))
                continue;

            operations.Add(new ApiOperationDescriptor(
                ApiOperationKind.MessageSchema,
                identifier,
                null,
                ContractSecurityReader.GetString(message, "name") ?? name,
                ContractSecurityReader.GetString(message, "summary") ?? ContractSecurityReader.GetString(message, "title"),
                ContractSchemaRenderer.Render(message["payload"], bundled, resolver),
                null,
                EffectiveAuthRequirement.Unknown));
        }
    }

    private static List<AuthRequirementAlternative>? ReadSecurity(
        JsonNode? node,
        bool isV3,
        JsonObject bundled,
        ImmutableSnapshotRefResolver resolver,
        bool declared = true)
    {
        if (!declared)
            return null;

        if (!isV3)
            return ContractSecurityReader.ReadRequirementList(node, declared: true)!.ToList();

        if (node is not JsonArray array)
            throw new InvalidDataException("AsyncAPI 3 security must be an array.");

        var alternatives = new List<AuthRequirementAlternative>();
        foreach (var item in array)
        {
            resolver.ThrowIfTimedOut();
            var reference = ContractSecurityReader.GetString(item as JsonObject, "$ref");
            if (ContractRefBundler.Dereference(item, bundled, resolver) is not JsonObject scheme)
                throw new InvalidDataException("AsyncAPI 3 security item must be a security scheme.");

            var name = reference is not null
                ? reference[(reference.LastIndexOf('/') + 1)..]
                : ContractSecurityReader.GetString(scheme, "name") ?? ContractSecurityReader.GetString(scheme, "type") ?? "inline";
            alternatives.Add(new AuthRequirementAlternative(
                [new AuthSchemeRequirement(name, ContractSecurityReader.ReadStrings(scheme["scopes"]))]));
        }

        return alternatives;
    }

    private static JsonNode? CombinePayloads(IEnumerable<JsonNode?> messages, JsonObject bundled, ImmutableSnapshotRefResolver resolver)
    {
        var payloads = messages
            .Select(m => PayloadOf(m, bundled, resolver))
            .Where(p => p is not null)
            .ToArray();

        return payloads.Length switch
        {
            0 => null,
            1 => payloads[0],
            _ => new JsonObject { ["oneOf"] = new JsonArray(payloads.Select(p => p!.DeepClone()).ToArray()) }
        };
    }

    private static JsonNode? PayloadOf(JsonNode? message, JsonObject bundled, ImmutableSnapshotRefResolver resolver)
    {
        if (ContractRefBundler.Dereference(message, bundled, resolver) is not JsonObject resolved)
            return null;

        if (resolved["oneOf"] is JsonArray oneOf)
            return CombinePayloads(oneOf, bundled, resolver);

        return resolved["payload"];
    }

    private static bool IsRef(JsonNode? node) => node is JsonObject obj && obj.ContainsKey("$ref");
}
