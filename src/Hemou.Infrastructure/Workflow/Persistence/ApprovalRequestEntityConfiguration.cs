using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Workflow.Persistence;

public sealed class ApprovalRequestEntityConfiguration : IEntityTypeConfiguration<ApprovalRequest>
{
    public void Configure(EntityTypeBuilder<ApprovalRequest> builder)
    {
        builder.ToTable("approval_requests", "workflow");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, g => ApprovalId.From(g))
            .ValueGeneratedNever();

        builder.Property(x => x.WorkflowRunId)
            .HasColumnName("workflow_run_id")
            .HasConversion(id => id.Value, g => WorkflowRunId.From(g))
            .IsRequired();

        builder.Property(x => x.ToolName).HasColumnName("tool_name").IsRequired();
        builder.Property(x => x.TargetResource).HasColumnName("target_resource").IsRequired();

        builder.ComplexProperty(x => x.Diff, diff =>
        {
            diff.Property(d => d.TargetVersionETag).HasColumnName("target_version_etag");
            diff.Property(d => d.BeforeStateJson).HasColumnName("before_state").HasColumnType("jsonb").IsRequired();
            diff.Property(d => d.AfterStateJson).HasColumnName("after_state").HasColumnType("jsonb").IsRequired();
            diff.Property(d => d.FinalValidatedArgsJson).HasColumnName("final_validated_args").HasColumnType("jsonb").IsRequired();
        });

        builder.Property(x => x.EditedArgsJson).HasColumnName("edited_args").HasColumnType("jsonb");

        builder.Ignore(x => x.InvolvedDocumentIds);
        builder.Property<List<Guid>>("_involvedDocumentIds")
            .HasColumnName("involved_document_ids")
            .HasColumnType("uuid[]")
            .IsRequired();

        builder.Property(x => x.RequesterPrincipal)
            .HasColumnName("requester_principal")
            .HasConversion(p => p.ToString(), s => Principal.Parse(s))
            .IsRequired();

        builder.Property(x => x.ApproverPrincipal)
            .HasColumnName("approver_principal")
            .HasConversion(
                p => p == null ? null : p.ToString(),
                s => s == null ? null : Principal.Parse(s));

        builder.Property(x => x.ExecutorPrincipal)
            .HasColumnName("executor_principal")
            .HasConversion(
                p => p == null ? null : p.ToString(),
                s => s == null ? null : Principal.Parse(s));

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(s => s.ToString(), s => Enum.Parse<ApprovalStatus>(s))
            .IsRequired();

        builder.Property(x => x.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasConversion(k => k.Value, s => new IdempotencyKey(s))
            .IsRequired();

        builder.Property(x => x.PayloadHash).HasColumnName("payload_hash").IsRequired();
        builder.Property(x => x.ExecutionIntentRecordedAtUtc).HasColumnName("execution_intent_recorded_at");
        builder.Property(x => x.DispatchAttemptedAtUtc).HasColumnName("dispatch_attempted_at");
        builder.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at").IsRequired();
        builder.Property(x => x.DecidedAtUtc).HasColumnName("decided_at");
        builder.Property(x => x.ExecutedAtUtc).HasColumnName("executed_at");
        builder.Property(x => x.DecisionNote).HasColumnName("decision_note");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.StatusUpdatedAtUtc).HasColumnName("status_updated_at").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken().IsRequired();
    }
}
