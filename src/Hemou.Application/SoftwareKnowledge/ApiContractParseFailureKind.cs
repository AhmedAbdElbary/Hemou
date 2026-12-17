namespace Hemou.Application.SoftwareKnowledge;

public enum ApiContractParseFailureKind
{
    Unsupported,
    Malformed,
    SecurityViolation,
    LimitExceeded,
    Timeout
}