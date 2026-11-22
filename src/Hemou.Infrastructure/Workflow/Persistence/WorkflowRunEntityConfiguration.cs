using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Workflow.Persistence;

public sealed class WorkflowRunEntityConfiguration : IEntityTypeConfiguration<WorkflowRun>
{
    public void Configure(EntityTypeBuilder<WorkflowRun> builder)
    {
        builder.ToTable("workflow_runs", "workflow");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, g => WorkflowRunId.From(g))
            .ValueGeneratedNever();

        builder.Property(x => x.ConversationId).HasColumnName("conversation_id").IsRequired();

        builder.Property(x => x.RequesterPrincipal)
            .HasColumnName("requester_principal")
            .HasConversion(p => p.ToString(), s => Principal.Parse(s))
            .IsRequired();

        builder.Ignore(x => x.InvolvedDocumentIds);
        builder.Property<List<Guid>>("_involvedDocumentIds")
            .HasColumnName("involved_document_ids")
            .HasColumnType("uuid[]")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(s => s.ToString(), s => Enum.Parse<WorkflowStatus>(s))
            .IsRequired();

        builder.Property(x => x.SerializedAgentState)
            .HasColumnName("serialized_agent_state")
            .HasColumnType("jsonb")
            .HasConversion(s => s.Json, json => new SerializedAgentState(json))
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken().IsRequired();

        builder.HasMany(x => x.Steps)
            .WithOne()
            .HasForeignKey("workflow_run_id")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Steps)
            .HasField("_steps")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
