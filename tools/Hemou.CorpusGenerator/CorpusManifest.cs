namespace Hemou.CorpusGenerator;

public sealed record CorpusManifest(
    int Seed,
    DateOnly ReferenceDate,
    IReadOnlyList<CorpusFileEntry> Files);
