using System.Text.Json.Nodes;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Reader;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Parses OpenAPI 3.0/3.1 (YAML or JSON) contracts with Microsoft.OpenApi. External refs are inlined from the
/// snapshot bundle beforehand and the reader is configured never to load references itself. Swagger 2.0 and
/// other versions yield an <see cref="ApiContractParseFailureKind.Unsupported"/> result.
/// </summary>
public sealed class OpenApiContractParser : IApiContractParser
{
    private static readonly string[] HttpMethods = ["get", "put", "post", "delete", "options", "head", "patch", "trace", "query"];
    private readonly IOptions<ApiContractParsingOptions> _options;

    public OpenApiContractParser(IOptions<ApiContractParsingOptions> options)
    {
        _options = options;
    }

    public ContractKind Kind => ContractKind.OpenApi;

    public Task<ApiContractParseResult> ParseAsync(
        ContractSnapshotBundle bundle,
        string relativePath,
        CancellationToken cancellationToken = default) =>
        ContractParseExecution.RunAsync(bundle, relativePath, _options.Value, r => Parse(relativePath, r), cancellationToken);

    private static ApiContractParseResult Parse(string relativePath, ImmutableSnapshotRefResolver resolver)
    {
        var mainFile = resolver.LoadMain(relativePath);
        if (ContractDocumentReader.Read(mainFile, resolver) is not JsonObject raw)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, "OpenAPI root must be an object.");

        if (raw.ContainsKey("swagger"))
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Unsupported, "Swagger 2.0 is not supported.");

        var specVersion = ContractSecurityReader.GetString(raw, "openapi");
        if (specVersion is null || !(specVersion.StartsWith("3.0", StringComparison.Ordinal) || specVersion.StartsWith("3.1", StringComparison.Ordinal)))
        {
            return ApiContractParseResult.Failure(
                ApiContractParseFailureKind.Unsupported,
                $"OpenAPI version '{specVersion}' is not supported (3.0 and 3.1 only).");
        }

        if (ContractRefBundler.Bundle(mainFile.RelativePath, raw, resolver) is not JsonObject bundled)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, "OpenAPI root must be an object.");

        var settings = new OpenApiReaderSettings
        {
            LoadExternalRefs = false,
            CustomExternalLoader = new DenyingOpenApiStreamLoader()
        };
        var (document, diagnostic) = OpenApiDocument.Parse(bundled.ToJsonString(), "json", settings);
        resolver.ThrowIfTimedOut();

        if (document is null || diagnostic is null || diagnostic.Errors.Count > 0)
        {
            var reason = diagnostic?.Errors.FirstOrDefault()?.ToString() ?? "OpenAPI document could not be read.";
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, reason);
        }

        if (diagnostic.SpecificationVersion == OpenApiSpecVersion.OpenApi2_0)
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Unsupported, "Swagger 2.0 is not supported.");

        var info = bundled["info"] as JsonObject;
        var rootSecurity = ContractSecurityReader.ReadRequirementList(bundled["security"], bundled.ContainsKey("security"));
        var schemes = ContractSecurityReader.ReadSchemes(bundled["components"]?["securitySchemes"] as JsonObject);
        var operations = ReadOperations(document, bundled, rootSecurity, resolver);

        var definition = new ApiContractDefinition(
            ContractKind.OpenApi,
            new ContractVersion(specVersion, ContractSecurityReader.GetString(info, "version")),
            ContractSecurityReader.GetString(info, "title"),
            schemes,
            operations);

        return ApiContractParseResult.Success(definition, resolver.ResolvedFiles);
    }

    private static List<ApiOperationDescriptor> ReadOperations(
        OpenApiDocument document,
        JsonObject bundled,
        IReadOnlyList<AuthRequirementAlternative>? rootSecurity,
        ImmutableSnapshotRefResolver resolver)
    {
        var operations = new List<ApiOperationDescriptor>();
        var rawPaths = bundled["paths"] as JsonObject;
        foreach (var (path, pathItem) in document.Paths ?? [])
        {
            resolver.ThrowIfTimedOut();
            if (pathItem?.Operations is null ||
                ContractRefBundler.Dereference(rawPaths?[path], bundled, resolver) is not JsonObject rawPath)
            {
                continue;
            }

            var declaredMethods = pathItem.Operations.Keys
                .Select(m => m.Method.ToLowerInvariant())
                .ToHashSet(StringComparer.Ordinal);

            foreach (var method in HttpMethods.Where(declaredMethods.Contains))
            {
                resolver.ThrowIfTimedOut();
                if (rawPath[method] is not JsonObject rawOperation)
                    continue;

                operations.Add(ReadOperation(path, method, rawOperation, bundled, rootSecurity, resolver));
            }
        }

        return operations;
    }

    private static ApiOperationDescriptor ReadOperation(
        string path,
        string method,
        JsonObject rawOperation,
        JsonObject bundled,
        IReadOnlyList<AuthRequirementAlternative>? rootSecurity,
        ImmutableSnapshotRefResolver resolver)
    {
        var upperMethod = method.ToUpperInvariant();
        var operationId = ContractSecurityReader.GetString(rawOperation, "operationId");
        var summary = ContractSecurityReader.GetString(rawOperation, "summary")
                      ?? ContractSecurityReader.GetString(rawOperation, "description");

        var requestBody = ContractRefBundler.Dereference(rawOperation["requestBody"], bundled, resolver) as JsonObject;
        var requestSchema = SelectContentSchema(requestBody, bundled, resolver);

        var responses = rawOperation["responses"] as JsonObject;
        var responseKey = responses?
            .Select(p => p.Key)
            .Where(k => k.StartsWith('2'))
            .Order(StringComparer.Ordinal)
            .FirstOrDefault() ?? (responses?.ContainsKey("default") == true ? "default" : null);
        var response = responseKey is null
            ? null
            : ContractRefBundler.Dereference(responses![responseKey], bundled, resolver) as JsonObject;
        var responseSchema = SelectContentSchema(response, bundled, resolver);

        var operationSecurity = ContractSecurityReader.ReadRequirementList(
            rawOperation["security"],
            rawOperation.ContainsKey("security"));

        return new ApiOperationDescriptor(
            ApiOperationKind.HttpEndpoint,
            string.IsNullOrWhiteSpace(operationId) ? $"{upperMethod} {path}" : operationId,
            upperMethod,
            path,
            summary,
            ContractSchemaRenderer.Render(requestSchema, bundled, resolver),
            ContractSchemaRenderer.Render(responseSchema, bundled, resolver),
            EffectiveAuthRequirement.Resolve(operationSecurity, rootSecurity));
    }

    private static JsonNode? SelectContentSchema(JsonObject? holder, JsonObject bundled, ImmutableSnapshotRefResolver resolver)
    {
        if (holder?["content"] is not JsonObject content || content.Count == 0)
            return null;

        var media = content
            .OrderBy(p => p.Key.Contains("json", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .First().Value;

        return (ContractRefBundler.Dereference(media, bundled, resolver) as JsonObject)?["schema"];
    }
}
