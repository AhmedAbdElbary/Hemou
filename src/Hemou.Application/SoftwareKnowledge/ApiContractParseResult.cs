using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

public sealed record ApiContractParseResult
{
    private ApiContractParseResult(
        ApiContractDefinition? definition,
        IReadOnlyList<ResolvedContractFile> resolvedFiles,
        ApiContractParseFailureKind? failureKind,
        string? failureReason)
    {
        Definition = definition;
        ResolvedFiles = resolvedFiles;
        FailureKind = failureKind;
        FailureReason = failureReason;
    }

    public ApiContractDefinition? Definition { get; }
    public IReadOnlyList<ResolvedContractFile> ResolvedFiles { get; }
    public ApiContractParseFailureKind? FailureKind { get; }
    public string? FailureReason { get; }
    public bool IsSuccess => Definition is not null;

    public static ApiContractParseResult Success(
        ApiContractDefinition definition,
        IReadOnlyList<ResolvedContractFile> resolvedFiles)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(resolvedFiles);
        return new ApiContractParseResult(definition, resolvedFiles, null, null);
    }

    public static ApiContractParseResult Failure(ApiContractParseFailureKind kind, string reason) =>
        new(null, [], kind, reason);
}