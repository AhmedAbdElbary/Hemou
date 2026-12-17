using Hemou.Application.SoftwareKnowledge;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Runs a synchronous parse body under the resolver's timeout and maps sandbox/limit violations and malformed
/// input to <see cref="ApiContractParseResult"/> failures so a single bad contract never breaks a sync.
/// </summary>
public static class ContractParseExecution
{
    public static async Task<ApiContractParseResult> RunAsync(
        ContractSnapshotBundle bundle,
        string relativePath,
        ApiContractParsingOptions options,
        Func<ImmutableSnapshotRefResolver, ApiContractParseResult> parse,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(parse);

        using var resolver = new ImmutableSnapshotRefResolver(bundle, options, cancellationToken);
        try
        {
            var result = await Task.Run(() => parse(resolver), resolver.Token).WaitAsync(resolver.Token);
            return EnsureUniqueIdentifiers(result);
        }
        catch (ContractResolutionException ex)
        {
            return ApiContractParseResult.Failure(MapFailure(ex), ex.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ApiContractParseResult.Failure(
                ApiContractParseFailureKind.Timeout,
                $"Contract parsing exceeded ParseTimeoutSeconds ({options.ParseTimeoutSeconds}).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, ex.Message);
        }
    }

    private static ApiContractParseResult EnsureUniqueIdentifiers(ApiContractParseResult result)
    {
        if (result.Definition is null)
            return result;

        var duplicate = result.Definition.Operations
            .GroupBy(o => o.Identifier, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() > 1);

        return duplicate is null
            ? result
            : ApiContractParseResult.Failure(
                ApiContractParseFailureKind.Malformed,
                $"Duplicate operation identifier '{duplicate.Key}'.");
    }

    private static ApiContractParseFailureKind MapFailure(ContractResolutionException ex)
    {
        if (ex.IsSecurityViolation)
            return ApiContractParseFailureKind.SecurityViolation;

        return ex.Failure switch
        {
            ContractResolutionFailure.NotFound => ApiContractParseFailureKind.Malformed,
            ContractResolutionFailure.Timeout => ApiContractParseFailureKind.Timeout,
            _ => ApiContractParseFailureKind.LimitExceeded
        };
    }
}
