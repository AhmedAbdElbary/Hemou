namespace Hemou.Api.Tests.Fakes;

[CollectionDefinition(Name)]
public sealed class ApiPostgresCollection : ICollectionFixture<ApiPostgresFixture>
{
    public const string Name = "ApiPostgres";
}
