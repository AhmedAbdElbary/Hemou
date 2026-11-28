namespace Hemou.Domain.Evaluation;

public readonly record struct EvalRunId(Guid Value)
{
    public static EvalRunId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString("D");
}
