using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class CodeUnitConfiguration : IEntityTypeConfiguration<CodeUnitEntity>
{
    public void Configure(EntityTypeBuilder<CodeUnitEntity> builder)
    {
        builder.ToTable("code_units", "software_knowledge");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.RepositoryId).HasColumnName("repository_id").IsRequired();
        builder.Property(x => x.RelativePath).HasColumnName("relative_path").IsRequired();
        builder.Property(x => x.Language).HasColumnName("language").IsRequired();
        builder.Property(x => x.FileHash).HasColumnName("file_hash").IsRequired();
        builder.Property(x => x.CommitSha).HasColumnName("commit_sha").IsRequired();
        builder.Property(x => x.LineCount).HasColumnName("line_count").IsRequired();
        builder.Property(x => x.HasParseErrors).HasColumnName("has_parse_errors").IsRequired();
        builder.Property(x => x.AllowedPrincipals)
            .HasColumnName("allowed_principals")
            .HasColumnType("text[]")
            .IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(x => new { x.RepositoryId, x.RelativePath }).IsUnique();

        builder.HasMany(x => x.Symbols)
            .WithOne(s => s.CodeUnit)
            .HasForeignKey(s => s.CodeUnitId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
