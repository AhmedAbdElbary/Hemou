namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

public enum ContractResolutionFailure
{
    AbsolutePath,
    UriScheme,
    NetworkPath,
    PathTraversal,
    SymbolicLink,
    InvalidCharacters,
    NotFound,
    FileTooLarge,
    TooManyFiles,
    TotalBytesExceeded,
    ExpandedNodesExceeded,
    DepthExceeded,
    Timeout
}