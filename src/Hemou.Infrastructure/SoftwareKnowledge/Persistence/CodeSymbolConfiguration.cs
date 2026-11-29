using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class CodeSymbolConfiguration : IEntityTypeConfiguration<CodeSymbolEntity>
{
    public void Configure(EntityTypeBuilder<CodeSymbolEntity> builder)
    {
        builder.ToTable("code_symbols", "software_knowledge");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.CodeUnitId).HasColumnName("code_unit_id").IsRequired();
        builder.Property(x => x.RepositoryId).HasColumnName("repository_id").IsRequired();
        builder.Property(x => x.Kind).HasColumnName("kind").IsRequired();
        builder.Property(x => x.FullyQualifiedName).HasColumnName("fully_qualified_name").IsRequired();
        builder.Property(x => x.Signature).HasColumnName("signature").IsRequired();
        builder.Property(x => x.DocComment).HasColumnName("doc_comment");
        builder.Property(x => x.StartLine).HasColumnName("start_line").IsRequired();
        builder.Property(x => x.EndLine).HasColumnName("end_line").IsRequired();
        builder.Property(x => x.AllowedPrincipals)
            .HasColumnName("allowed_principals")
            .HasColumnType("text[]")
            .IsRequired();
    }
}
