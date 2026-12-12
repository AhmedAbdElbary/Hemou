namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

public sealed class ApiContractParsingOptions
{
    public const string SectionName = "Hemou:CodeKnowledge:Contracts";

    /// <summary>Maximum nesting depth of <c>$ref</c> expansions (external inlining and schema rendering).</summary>
    public int MaxSchemaDepth { get; set; } = 32;

    public int MaxSpecFileBytes { get; set; } = 1_048_576;

    /// <summary>Maximum number of distinct referenced/imported files per contract (the main file excluded).</summary>
    public int MaxReferencedFiles { get; set; } = 64;

    /// <summary>Maximum bytes loaded for one contract, the main file included.</summary>
    public long MaxTotalReferencedBytes { get; set; } = 8_388_608;

    /// <summary>Maximum nodes added by reference expansion (inlined refs, YAML alias expansion, rendered schemas).</summary>
    public int MaxExpandedNodes { get; set; } = 200_000;

    public int ParseTimeoutSeconds { get; set; } = 10;
}