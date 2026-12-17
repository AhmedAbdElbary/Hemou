namespace Hemou.Domain.Workflow;

public sealed record ActionDiff
{
    public ActionDiff(
        string beforeStateJson,
        string afterStateJson,
        string finalValidatedArgsJson,
        string? targetVersionETag)
    {
        if (string.IsNullOrWhiteSpace(beforeStateJson))
            throw new ArgumentException("BeforeStateJson cannot be empty.", nameof(beforeStateJson));
        if (string.IsNullOrWhiteSpace(afterStateJson))
            throw new ArgumentException("AfterStateJson cannot be empty.", nameof(afterStateJson));
        if (string.IsNullOrWhiteSpace(finalValidatedArgsJson))
            throw new ArgumentException("FinalValidatedArgsJson cannot be empty.", nameof(finalValidatedArgsJson));

        BeforeStateJson = beforeStateJson;
        AfterStateJson = afterStateJson;
        FinalValidatedArgsJson = finalValidatedArgsJson;
        TargetVersionETag = string.IsNullOrWhiteSpace(targetVersionETag) ? null : targetVersionETag.Trim();
    }

    public string BeforeStateJson { get; }
    public string AfterStateJson { get; }
    public string FinalValidatedArgsJson { get; }
    public string? TargetVersionETag { get; }
}
