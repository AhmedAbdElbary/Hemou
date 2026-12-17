using Testcontainers.PostgreSql;

namespace Hemou.Api.Tests.Fakes;

public sealed class ApiPostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgvector/pgvector:pg17")
        .WithDatabase("hemou_api_test")
        .WithUsername("hemou")
        .WithPassword("hemou_test_pw")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
