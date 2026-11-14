using Hemou.Domain.Knowledge.Revisions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Knowledge.Revisions;

public sealed class RevisionGroupEntityConfiguration : IEntityTypeConfiguration<RevisionGroup>
{
    public void Configure(EntityTypeBuilder<RevisionGroup> builder)
    {
        builder.ToTable("revision_groups", "knowledge");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.IdentityKey)
            .HasColumnName("identity_key")
            .HasConversion(k => k.Value, v => new RevisionIdentityKey(v))
            .IsRequired();
        builder.Property(x => x.DocumentType).HasColumnName("document_type").IsRequired();
        builder.Property(x => x.CurrentDocumentId).HasColumnName("current_document_id");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at").IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.Ignore(x => x.DomainEvents);
    }
}
