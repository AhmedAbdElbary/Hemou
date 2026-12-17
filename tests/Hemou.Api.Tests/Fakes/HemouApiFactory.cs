using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Hemou.Api.Tests.Fakes;

public sealed class HemouApiFactory : WebApplicationFactory<Program>
{
    public FakeChatClient ChatClient { get; } = new();
    public FakeEmbeddingGenerator EmbeddingGenerator { get; } = new();

    public HttpClient CreateAuthenticatedClient(
        string subject,
        string[] roles,
        string[]? groups = null)
    {
        var client = CreateClient();
        var token = TestJwtTokenIssuer.IssueToken(subject, roles, groups);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Hemou", "Host=127.0.0.1;Port=5432;Database=hemou_test;Username=hemou;Password=hemou_test_pw");
        builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "false");
        builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
        builder.UseSetting("Hemou:Auth:Authority", string.Empty);
        builder.UseSetting("Hemou:Auth:Audience", TestJwtTokenIssuer.Audience);
        builder.UseSetting("Hemou:Auth:ValidIssuers:0", TestJwtTokenIssuer.Issuer);
        builder.UseSetting("Hemou:Auth:RequireHttpsMetadata", "true");
        builder.UseSetting("Hemou:Auth:ClockSkewSeconds", "5");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IChatClient>();
            services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
            services.AddSingleton<IChatClient>(ChatClient);
            services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(EmbeddingGenerator);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.Configuration = new OpenIdConnectConfiguration();
                options.TokenValidationParameters.IssuerSigningKey = TestJwtTokenIssuer.SecurityKey;
            });
        });
    }
}
