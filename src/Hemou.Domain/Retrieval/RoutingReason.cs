namespace Hemou.Domain.Retrieval;

public enum RoutingReason
{
    ManualOverride,
    StructuredMetadata,
    ApiIntent,
    EventIntent,
    RpcIntent,
    CodeIntent,
    DocsIntent,
    MixedIntent,
    LlmClassified,
    Fallback,
    ImpactIntent
}
