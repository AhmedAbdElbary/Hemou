using System.ComponentModel.DataAnnotations;

namespace Hemou.MockInternalApi;

public sealed class MockInternalApiAuthOptions
{
    public const string SectionName = "MockInternalApi:Auth";

    public string Authority { get; init; } = string.Empty;

    [MinLength(1)]
    public string[] ValidAudiences { get; init; } = ["hemou-api", "hemou-internal-api"];

    public string[] ValidIssuers { get; init; } = [];

    public bool RequireHttpsMetadata { get; init; } = true;

    [Range(0, 300)]
    public int ClockSkewSeconds { get; init; } = 30;
}
