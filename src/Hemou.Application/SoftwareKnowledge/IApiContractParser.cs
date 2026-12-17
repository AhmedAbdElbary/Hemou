using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

public interface IApiContractParser
{
    ContractKind Kind { get; }

    /// <summary>
    /// Parses <paramref name="relativePath"/> from the bundle. Referenced files are resolved only from the bundle.
    /// Malformed, unsupported or over-limit specifications produce a failure result rather than an exception.
    /// </summary>
    Task<ApiContractParseResult> ParseAsync(
        ContractSnapshotBundle bundle,
        string relativePath,
        CancellationToken cancellationToken = default);
}