namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>Raised when a contract reference violates the snapshot sandbox policy or a resource cap.</summary>
public sealed class ContractResolutionException : Exception
{
    public ContractResolutionException(ContractResolutionFailure failure, string message)
        : base(message)
    {
        Failure = failure;
    }

    public ContractResolutionFailure Failure { get; }

    public bool IsSecurityViolation => Failure is ContractResolutionFailure.AbsolutePath
        or ContractResolutionFailure.UriScheme
        or ContractResolutionFailure.NetworkPath
        or ContractResolutionFailure.PathTraversal
        or ContractResolutionFailure.SymbolicLink
        or ContractResolutionFailure.InvalidCharacters;
}