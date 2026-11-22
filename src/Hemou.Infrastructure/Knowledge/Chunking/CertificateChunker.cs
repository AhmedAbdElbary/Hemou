using System.Text;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed class CertificateChunker(ITokenCounter tokenCounter) : IDocumentChunker
{
    public string DocumentType => "Certificate";

    public IReadOnlyList<ChunkDraft> Chunk(
        ParsedDocument document,
        ChunkingBudget budget,
        string title,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(budget);

        var meta = metadata ?? document.Attributes;
        var certNo = meta.GetValueOrDefault("certificate_number") ?? title;
        var std = meta.GetValueOrDefault("standard") ?? meta.GetValueOrDefault("certificate_type") ?? string.Empty;
        var grade = meta.GetValueOrDefault("material_grade") ?? string.Empty;
        var headerPrefix = $"Certificate {certNo} · {std} · {grade}".Trim(' ', '·');

        var bodyText = string.Join(
            '\n',
            document.Blocks
                .Where(b => b.Kind is not ParsedBlockKind.Header and not ParsedBlockKind.Footer)
                .Select(b => b.Text)
                .Where(t => !string.IsNullOrWhiteSpace(t)));

        var sb = new StringBuilder();
        sb.AppendLine(headerPrefix);
        foreach (var kv in meta.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine($"{kv.Key}: {kv.Value}");
        if (!string.IsNullOrWhiteSpace(bodyText))
            sb.AppendLine(bodyText);

        var content = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(content))
            return [];

        return
        [
            new ChunkDraft(
                0,
                content,
                $"{headerPrefix}\n{content}",
                tokenCounter.CountTokens(content),
                PageNumber: 1,
                SectionPath: "certificate")
        ];
    }
}
