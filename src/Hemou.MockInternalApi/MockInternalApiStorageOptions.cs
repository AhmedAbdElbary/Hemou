namespace Hemou.MockInternalApi;

public sealed class MockInternalApiStorageOptions
{
    public const string SectionName = "MockInternalApi:Storage";

    public string DatabasePath { get; init; } = Path.Combine(
        Path.GetTempPath(),
        "hemou-mock-internal-api.db");
}
