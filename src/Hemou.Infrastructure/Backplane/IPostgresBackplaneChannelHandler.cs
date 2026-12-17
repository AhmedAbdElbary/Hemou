namespace Hemou.Infrastructure.Backplane;

public interface IPostgresBackplaneChannelHandler
{
    string Channel { get; }

    Task HandleNotificationAsync(string payload, CancellationToken cancellationToken);

    Task OnReconnectedAsync(CancellationToken cancellationToken);
}
