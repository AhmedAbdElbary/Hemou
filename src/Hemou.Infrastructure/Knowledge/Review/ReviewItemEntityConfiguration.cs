using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Review;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Knowledge.Review;

public sealed class ReviewItemEntityConfiguration : IEntityTypeConfiguration<ReviewItem>
{
    public void Configure(EntityTypeBuilder<ReviewItem> builder)
    {
        builder.ToTable("review_items", "knowledge");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
        builder.Property(x => x.FieldName).HasColumnName("field_name");
        builder.Property(x => x.Reason).HasColumnName("reason").IsRequired();
        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(s => s.ToString(), v => Enum.Parse<ReviewStatus>(v))
            .IsRequired();
        builder.Property(x => x.Reviewer).HasColumnName("reviewer");
        builder.Property(x => x.Decision)
            .HasColumnName("decision")
            .HasConversion(
                d => d.HasValue ? d.Value.ToString() : null,
                v => string.IsNullOrWhiteSpace(v) ? null : Enum.Parse<ReviewDecision>(v));
        builder.Property(x => x.DecisionNote).HasColumnName("decision_note");
        builder.Property(x => x.CorrectedValue).HasColumnName("corrected_value");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.ResolvedAtUtc).HasColumnName("resolved_at");
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(x => x.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Ignore(x => x.DomainEvents);
    }
}
