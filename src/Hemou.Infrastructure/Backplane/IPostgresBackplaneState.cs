namespace Hemou.Infrastructure.Backplane;

public interface IPostgresBackplaneState
{
    bool IsEnabled { get; }

    bool IsConnected { get; }
}
