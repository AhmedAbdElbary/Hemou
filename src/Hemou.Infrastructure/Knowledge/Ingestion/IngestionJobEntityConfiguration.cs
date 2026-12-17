using Hemou.Domain.Knowledge;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionJobEntityConfiguration : IEntityTypeConfiguration<IngestionJob>
{
    public void Configure(EntityTypeBuilder<IngestionJob> builder)
    {
        builder.ToTable("ingestion_jobs", "knowledge");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Source).HasColumnName("source").IsRequired();

        builder.Property(x => x.Kind)
            .HasColumnName("kind")
            .HasConversion(k => k.ToString(), v => Enum.Parse<IngestionJobKind>(v))
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(s => s.ToString(), v => Enum.Parse<IngestionJobStatus>(v))
            .IsRequired();

        builder.Property(x => x.Discovered).HasColumnName("discovered").IsRequired();
        builder.Property(x => x.Processed).HasColumnName("processed").IsRequired();
        builder.Property(x => x.Skipped).HasColumnName("skipped").IsRequired();
        builder.Property(x => x.Failed).HasColumnName("failed").IsRequired();
        builder.Property(x => x.Deleted).HasColumnName("deleted").IsRequired();
        builder.Property(x => x.EmbeddingCalls).HasColumnName("embedding_calls").IsRequired();
        builder.Property(x => x.RequestedAtUtc).HasColumnName("requested_at").IsRequired();
        builder.Property(x => x.StartedAtUtc).HasColumnName("started_at");
        builder.Property(x => x.HeartbeatAtUtc).HasColumnName("heartbeat_at");
        builder.Property(x => x.CompletedAtUtc).HasColumnName("completed_at");
        builder.Property(x => x.ClaimedBy).HasColumnName("claimed_by");
        builder.Property(x => x.LeaseToken).HasColumnName("lease_token");
        builder.Property(x => x.ErrorMessage).HasColumnName("error_message");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.TargetDocumentId).HasColumnName("target_document_id");
        builder.Property(x => x.RetryCount).HasColumnName("retry_count").IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.Ignore(x => x.DomainEvents);
    }
}
