namespace Hemou.Infrastructure.Backplane;

public interface IPostgresBackplaneNotifier
{
    Task NotifyAsync(string channel, string payload, CancellationToken cancellationToken = default);
}
