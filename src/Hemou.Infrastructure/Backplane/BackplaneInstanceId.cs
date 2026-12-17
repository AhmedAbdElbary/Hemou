namespace Hemou.Infrastructure.Backplane;

public sealed class BackplaneInstanceId
{
    public string Value { get; } = Guid.NewGuid().ToString("N")[..12];
}
