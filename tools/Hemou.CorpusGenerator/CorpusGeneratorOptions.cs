namespace Hemou.CorpusGenerator;

public sealed class CorpusGeneratorOptions
{
    public const string SectionName = "CorpusGenerator";

    public string OutputPath { get; set; } = Path.Combine("samples", "synthetic-corpus");

    public int Seed { get; set; } = 42;

    public DateOnly ReferenceDate { get; set; } = new(2026, 6, 1);
}
