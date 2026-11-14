using System.Text.Json;
using Hemou.Domain.Knowledge.Extraction;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class ExtractedFieldEntityConfiguration : IEntityTypeConfiguration<ExtractedField>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<ExtractedField> builder)
    {
        builder.ToTable("extracted_fields", "knowledge");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
        builder.Property(x => x.FieldName).HasColumnName("field_name").IsRequired();
        builder.Property(x => x.Value).HasColumnName("value").IsRequired();
        builder.Property(x => x.NormalizedValue).HasColumnName("normalized_value");
        builder.Property(x => x.Confidence).HasColumnName("confidence").IsRequired();
        builder.Property(x => x.Method)
            .HasColumnName("method")
            .HasConversion(m => m.ToString(), v => Enum.Parse<ExtractionMethod>(v))
            .IsRequired();
        builder.Property(x => x.Page).HasColumnName("page").IsRequired();
        builder.Property(x => x.PageWidthPdfUnits).HasColumnName("page_width_pdf_units").IsRequired();
        builder.Property(x => x.PageHeightPdfUnits).HasColumnName("page_height_pdf_units").IsRequired();
        builder.Property(x => x.Bbox)
            .HasColumnName("bbox")
            .HasColumnType("jsonb")
            .HasConversion(
                b => JsonSerializer.Serialize(b, JsonOptions),
                s => JsonSerializer.Deserialize<BoundingBox>(s, JsonOptions) ?? new BoundingBox(0, 0, 1, 1, 1, 1))
            .IsRequired();
        builder.Property(x => x.IsPersonalData).HasColumnName("is_personal_data").IsRequired();
        builder.Property(x => x.IsHumanCorrected).HasColumnName("is_human_corrected").IsRequired();
        builder.Property(x => x.CorrectedBy).HasColumnName("corrected_by");
        builder.Property(x => x.CorrectedAtUtc).HasColumnName("corrected_at");
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();
        builder.Property(x => x.ExtractorVersion).HasColumnName("extractor_version").IsRequired();
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at").IsRequired();
    }
}
