using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class ApiOperationConfiguration : IEntityTypeConfiguration<ApiOperationEntity>
{
    public void Configure(EntityTypeBuilder<ApiOperationEntity> builder)
    {
        builder.ToTable("api_operations", "software_knowledge");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.ApiContractId).HasColumnName("api_contract_id").IsRequired();
        builder.Property(x => x.OperationKind).HasColumnName("operation_kind").IsRequired();
        builder.Property(x => x.Identifier).HasColumnName("identifier").IsRequired();
        builder.Property(x => x.MethodOrDirection).HasColumnName("method_or_direction");
        builder.Property(x => x.PathOrTopic).HasColumnName("path_or_topic");
        builder.Property(x => x.Summary).HasColumnName("summary");
        builder.Property(x => x.RequestSchemaJson).HasColumnName("request_schema_json").HasColumnType("jsonb");
        builder.Property(x => x.ResponseSchemaJson).HasColumnName("response_schema_json").HasColumnType("jsonb");
        builder.Property(x => x.EffectiveAuthRequirementsJson)
            .HasColumnName("effective_auth_requirements_json")
            .HasColumnType("jsonb")
            .IsRequired();
        builder.Property(x => x.AllowedPrincipals)
            .HasColumnName("allowed_principals")
            .HasColumnType("text[]")
            .IsRequired();

        builder.HasIndex(x => new { x.ApiContractId, x.Identifier }).IsUnique();
    }
}