using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class CodeRepositoryConfiguration : IEntityTypeConfiguration<CodeRepositoryEntity>
{
    public void Configure(EntityTypeBuilder<CodeRepositoryEntity> builder)
    {
        builder.ToTable("code_repositories", "software_knowledge");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.Name).HasColumnName("name").IsRequired();
        builder.Property(x => x.RemoteUrl).HasColumnName("remote_url").IsRequired();
        builder.Property(x => x.Branch).HasColumnName("branch").IsRequired();
        builder.Property(x => x.LastSyncedCommitSha).HasColumnName("last_synced_commit_sha");
        builder.Property(x => x.AclHash).HasColumnName("acl_hash").IsRequired();
        builder.Property(x => x.AllowedPrincipals)
            .HasColumnName("allowed_principals")
            .HasColumnType("text[]")
            .IsRequired();
        builder.Property(x => x.AclVersion).HasColumnName("acl_version").IsRequired().IsConcurrencyToken();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(x => x.Name).IsUnique();
    }
}
