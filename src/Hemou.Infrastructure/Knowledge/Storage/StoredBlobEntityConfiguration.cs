using Hemou.Domain.Knowledge;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class StoredBlobEntityConfiguration : IEntityTypeConfiguration<StoredBlob>
{
    public void Configure(EntityTypeBuilder<StoredBlob> builder)
    {
        builder.ToTable("blobs", "knowledge");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("hash")
            .HasColumnType("char(64)")
            .HasConversion(
                hash => hash.Value,
                value => BlobHash.Parse(value.TrimEnd()))
            .ValueGeneratedNever();

        builder.Property(x => x.Size)
            .HasColumnName("size_bytes")
            .HasConversion(
                size => size.Value,
                value => ByteSize.From(value))
            .IsRequired();

        builder.Property(x => x.MimeType)
            .HasColumnName("mime_type")
            .HasConversion(
                mime => mime.Value,
                value => MimeType.Parse(value))
            .IsRequired();

        builder.Property(x => x.ReferenceCount)
            .HasColumnName("reference_count")
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAtUtc)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Ignore(x => x.DomainEvents);
    }
}
