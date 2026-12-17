using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class ApiContractConfiguration : IEntityTypeConfiguration<ApiContractEntity>
{
    public void Configure(EntityTypeBuilder<ApiContractEntity> builder)
    {
        builder.ToTable("api_contracts", "software_knowledge");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.RepositoryId).HasColumnName("repository_id");
        builder.Property(x => x.SourceName).HasColumnName("source_name").IsRequired();
        builder.Property(x => x.RelativePath).HasColumnName("relative_path").IsRequired();
        builder.Property(x => x.ContractKind).HasColumnName("contract_kind").IsRequired();
        builder.Property(x => x.SpecVersion).HasColumnName("spec_version").IsRequired();
        builder.Property(x => x.Title).HasColumnName("title");
        builder.Property(x => x.Version).HasColumnName("version");
        builder.Property(x => x.CommitSha).HasColumnName("commit_sha");
        builder.Property(x => x.FileHash).HasColumnName("file_hash").IsRequired();
        builder.Property(x => x.DependencyFingerprint).HasColumnName("dependency_fingerprint").IsRequired();
        builder.Property(x => x.SecuritySchemesJson)
            .HasColumnName("security_schemes_json")
            .HasColumnType("jsonb")
            .IsRequired();
        builder.Property(x => x.AllowedPrincipals)
            .HasColumnName("allowed_principals")
            .HasColumnType("text[]")
            .IsRequired();
        builder.Property(x => x.AclVersion).HasColumnName("acl_version").IsRequired().IsConcurrencyToken();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(x => new { x.RepositoryId, x.RelativePath }).IsUnique();

        builder.HasMany(x => x.Operations)
            .WithOne(o => o.ApiContract)
            .HasForeignKey(o => o.ApiContractId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}