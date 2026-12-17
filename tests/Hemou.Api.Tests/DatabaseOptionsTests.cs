using System.Net;
using Hemou.Api.Tests.Fakes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Tests;

public sealed class DatabaseOptionsTests
{
    [Fact]
    public void Startup_MissingConnectionString_ThrowsOptionsValidationExceptionNamingKey()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "false");
            builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Hemou"] = string.Empty
                });
            });
        });

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("ConnectionStrings:Hemou", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_ValidConnectionString_StartsSuccessfully()
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
