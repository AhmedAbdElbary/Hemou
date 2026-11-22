using Hemou.Domain.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Workflow.Persistence;

public sealed class WorkflowStepEntityConfiguration : IEntityTypeConfiguration<WorkflowStep>
{
    public void Configure(EntityTypeBuilder<WorkflowStep> builder)
    {
        builder.ToTable("workflow_steps", "workflow");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property<WorkflowRunId>("workflow_run_id")
            .HasColumnName("workflow_run_id")
            .HasConversion(id => id.Value, g => WorkflowRunId.From(g))
            .IsRequired();
        builder.Property(x => x.Ordinal).HasColumnName("ordinal").IsRequired();
        builder.Property(x => x.StepName).HasColumnName("step_name").IsRequired();
        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(s => s.ToString(), s => Enum.Parse<WorkflowStepStatus>(s))
            .IsRequired();
        builder.Property(x => x.SummaryJson)
            .HasColumnName("summary_json")
            .HasColumnType("jsonb")
            .IsRequired();
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
    }
}
