using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public interface IDbSession
{
    NpgsqlConnection? Connection { get; }
    NpgsqlTransaction? Transaction { get; }

    void Attach(NpgsqlConnection connection, NpgsqlTransaction transaction);
    void Clear();
}
