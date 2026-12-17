namespace Hemou.Domain.Knowledge;

public enum KnowledgeSourceKind
{
    Document,   // Track A: PDF, Markdown, Runbooks
    Repository, // Track B: Git source code
    ApiSpec     // Track B: OpenAPI, AsyncAPI, gRPC .proto
}
