namespace Hemou.Domain.Audit;

public sealed record RedactionPolicy(
    bool EnablePiiRedaction,
    IReadOnlyList<string> PiiFieldNames,
    IReadOnlyList<string> RegexPatterns);
