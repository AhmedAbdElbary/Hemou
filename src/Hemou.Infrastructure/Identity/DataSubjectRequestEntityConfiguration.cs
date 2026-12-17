using Hemou.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Identity;

public sealed class DataSubjectRequestEntityConfiguration : IEntityTypeConfiguration<DataSubjectRequest>
{
    public void Configure(EntityTypeBuilder<DataSubjectRequest> builder)
    {
        builder.ToTable("data_subject_requests", "identity");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, g => DataSubjectRequestId.From(g))
            .ValueGeneratedNever();

        builder.Property(x => x.SubjectId)
            .HasColumnName("subject_id")
            .IsRequired();

        builder.Property(x => x.RequestType)
            .HasColumnName("request_type")
            .HasConversion<string>()
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .IsRequired();

        builder.Property(x => x.RequestedBy)
            .HasColumnName("requested_by")
            .IsRequired();

        builder.Property(x => x.RequestedAtUtc)
            .HasColumnName("requested_at_utc")
            .IsRequired();

        builder.Property(x => x.CompletedAtUtc)
            .HasColumnName("completed_at_utc");

        builder.Property(x => x.FailureReason)
            .HasColumnName("failure_reason");

        builder.Property(x => x.Reason)
            .HasColumnName("reason");

        builder.Ignore(x => x.CompletedSteps);
        builder.Property<List<string>>("_completedSteps")
            .HasColumnName("completed_steps")
            .HasColumnType("text[]")
            .IsRequired();
    }
}
