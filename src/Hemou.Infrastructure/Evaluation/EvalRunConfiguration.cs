using Hemou.Domain.Evaluation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Evaluation;

public sealed class EvalRunConfiguration : IEntityTypeConfiguration<EvalRun>
{
    public void Configure(EntityTypeBuilder<EvalRun> builder)
    {
        builder.ToTable("eval_runs", "evaluation");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, g => new EvalRunId(g));

        builder.Property(x => x.RunAtUtc).HasColumnName("run_at").IsRequired();
        builder.Property(x => x.Mode).HasColumnName("mode").HasConversion<string>().IsRequired();
        builder.Property(x => x.DatasetVersion).HasColumnName("dataset_version").IsRequired();
        builder.Property(x => x.ModelName).HasColumnName("model_name").IsRequired();
        builder.Property(x => x.PromptVersion).HasColumnName("prompt_version").IsRequired();
        builder.Property(x => x.IndexVersion).HasColumnName("index_version").IsRequired();
        builder.Property(x => x.MetricsJson).HasColumnName("metrics_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().IsRequired();
        builder.Property(x => x.RegressionDetected).HasColumnName("regression_detected").IsRequired();

        builder.HasMany(x => x.Results)
            .WithOne()
            .HasForeignKey(r => r.EvalRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Results).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.DomainEvents);
    }
}
