using Npgsql;

namespace Hemou.Infrastructure.Persistence;

internal sealed class DbSession : IDbSession
{
    public NpgsqlConnection? Connection { get; private set; }
    public NpgsqlTransaction? Transaction { get; private set; }

    public void Attach(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        Connection = connection;
        Transaction = transaction;
    }

    public void Clear()
    {
        Connection = null;
        Transaction = null;
    }
}
