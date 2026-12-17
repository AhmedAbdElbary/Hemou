using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Parsing;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed class LayeredMetadataExtractor(
    IDocumentTypeRegistry registry,
    IOptions<ExtractionOptions> options,
    ZoneTemplateExtractor zoneExtractor,
    LabelPositionExtractor labelExtractor,
    SpecHeaderFooterExtractor specExtractor,
    CertificateFieldExtractor certExtractor,
    FieldValidatorRegistry validatorRegistry,
    LlmRegionFallbackExtractor llmFallback) : IMetadataExtractor
{
    public string ExtractorVersion => options.Value.ExtractorVersion;

    public async Task<ExtractionResult> ExtractAsync(
        ParsedDocument document,
        string documentType,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var typeDef = registry.FindType(documentType);
        if (typeDef is null || typeDef.FieldSchemas.Count == 0)
            return new ExtractionResult([], ExtractorVersion, false, []);

        var extractedByName = new Dictionary<string, ExtractedFieldInput>(StringComparer.OrdinalIgnoreCase);

        // Layer 1: Zone template extraction
        foreach (var field in zoneExtractor.Extract(document, typeDef))
            extractedByName[field.FieldName] = field;

        // Layer 2a: Type-specific extractors
        foreach (var field in specExtractor.Extract(document, typeDef))
            extractedByName.TryAdd(field.FieldName, field);

        var knownKeys = new HashSet<string>(extractedByName.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var field in certExtractor.Extract(document, typeDef, knownKeys))
            extractedByName.TryAdd(field.FieldName, field);

        // Layer 2b: Label-by-position fallback for remaining fields
        knownKeys = new HashSet<string>(extractedByName.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var field in labelExtractor.Extract(document, typeDef, knownKeys))
            extractedByName.TryAdd(field.FieldName, field);

        // Layer 3: Validation + Normalization, plus Layer 4: LLM region fallback for missing required fields
        var firstPage = document.Pages.FirstOrDefault();
        var pageWidth = firstPage?.Width is > 0 ? firstPage.Width : 595.0;
        var pageHeight = firstPage?.Height is > 0 ? firstPage.Height : 842.0;
        var firstPageText = string.Join('\n', document.Blocks.Where(b => b.Locator.PageNumber is null or 1).Select(b => b.Text));

        var validatedFields = new List<ExtractedFieldInput>();
        var reviewReasons = new List<string>();
        var threshold = typeDef.ConfidenceThreshold ?? registry.DefaultConfidenceThreshold;

        foreach (var schema in typeDef.FieldSchemas)
        {
            if (!extractedByName.TryGetValue(schema.Name, out var candidate) && schema.Required)
            {
                var (llmField, unavailable) = await llmFallback.TryExtractAsync(
                    firstPageText,
                    schema,
                    1,
                    pageWidth,
                    pageHeight,
                    cancellationToken);

                if (unavailable)
                    reviewReasons.Add($"LLM region fallback unavailable or timed out for required field '{schema.Name}'.");

                if (llmField is not null)
                    candidate = llmField;
            }

            if (candidate is null)
            {
                if (schema.Required)
                    reviewReasons.Add($"Missing required field '{schema.Name}'.");
                continue;
            }

            var (isValid, normalized) = validatorRegistry.ValidateAndNormalize(
                candidate.Value,
                schema.ValidatorKey,
                schema.NormalizerKey,
                schema.ValidationRegex);

            var finalConfidence = isValid ? candidate.Confidence : Math.Min(candidate.Confidence, 0.45);
            var finalField = candidate with
            {
                NormalizedValue = normalized,
                Confidence = finalConfidence,
                IsPersonalData = schema.IsPersonalData
            };

            validatedFields.Add(finalField);

            if (!isValid)
                reviewReasons.Add($"Field '{schema.Name}' failed validation.");
            else if (finalConfidence < threshold)
                reviewReasons.Add($"Field '{schema.Name}' confidence {finalConfidence:F2} is below threshold {threshold:F2}.");
        }

        return new ExtractionResult(
            validatedFields,
            ExtractorVersion,
            reviewReasons.Count > 0,
            reviewReasons);
    }
}
