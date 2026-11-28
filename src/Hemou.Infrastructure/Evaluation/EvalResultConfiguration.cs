using Hemou.Domain.Evaluation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Evaluation;

public sealed class EvalResultConfiguration : IEntityTypeConfiguration<EvalResult>
{
    public void Configure(EntityTypeBuilder<EvalResult> builder)
    {
        builder.ToTable("eval_results", "evaluation");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.EvalRunId)
            .HasColumnName("eval_run_id")
            .HasConversion(id => id.Value, g => new EvalRunId(g))
            .IsRequired();
        builder.Property(x => x.QuestionId).HasColumnName("question_id").IsRequired();
        builder.Property(x => x.MetricsJson).HasColumnName("metrics_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.Passed).HasColumnName("passed").IsRequired();
    }
}
