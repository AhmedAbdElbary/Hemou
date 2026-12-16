using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Backplane;

public sealed class PostgresBackplaneState(
    IOptions<PostgresBackplaneOptions> options) : IPostgresBackplaneState
{
    private int _isConnected;

    public bool IsEnabled => options.Value.Enabled;

    public bool IsConnected => Volatile.Read(ref _isConnected) == 1;

    internal void SetConnected(bool connected) =>
        Volatile.Write(ref _isConnected, connected ? 1 : 0);
}
