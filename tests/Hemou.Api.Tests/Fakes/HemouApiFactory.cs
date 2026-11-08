using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hemou.Api.Tests.Fakes;

public sealed class HemouApiFactory : WebApplicationFactory<Program>
{
    public FakeChatClient ChatClient { get; } = new();
    public FakeEmbeddingGenerator EmbeddingGenerator { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Hemou", "Host=127.0.0.1;Port=5432;Database=hemou_test;Username=hemou");
        builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "false");
        builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IChatClient>();
            services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
            services.AddSingleton<IChatClient>(ChatClient);
            services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(EmbeddingGenerator);
        });
    }
}
