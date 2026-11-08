using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class PgVectorSmokeTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task VectorExtension_CanBeCreated_InPgVector17Container()
    {
        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();

        await using (var createCmd = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS vector;", conn))
        {
            await createCmd.ExecuteNonQueryAsync();
        }

        await using var checkCmd = new NpgsqlCommand(
            "SELECT extname FROM pg_extension WHERE extname = 'vector';", conn);
        var extName = await checkCmd.ExecuteScalarAsync() as string;

        Assert.Equal("vector", extName);
    }
}
