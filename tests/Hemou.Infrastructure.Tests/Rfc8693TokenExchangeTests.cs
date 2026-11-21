using System.Net;
using System.Text;
using Hemou.Infrastructure.Workflow;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class Rfc8693TokenExchangeTests
{
    [Fact]
    public async Task Rfc8693Strategy_PostsTokenExchangeGrant_AndReturnsExchangedToken()
    {
        string? capturedBody = null;
        var handler = new FakeHttpMessageHandler(async req =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"exchanged-token-xyz"}""", Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler);
        var opts = Options.Create(new ToolsOptions
        {
            InternalApiBaseUrl = "http://localhost:5050",
            TokenForwardingMode = "Rfc8693",
            TokenExchangeEndpoint = "http://keycloak:8080/realms/hemou/protocol/openid-connect/token",
            TokenExchangeClientId = "hemou-api"
        });

        var strategy = new Rfc8693TokenExchangeStrategy(
            httpClient,
            opts,
            NullLogger<Rfc8693TokenExchangeStrategy>.Instance);

        var result = await strategy.ResolveTokenAsync("orig-user-token", "hemou-internal-api");

        Assert.True(result.IsSuccess);
        Assert.Equal("exchanged-token-xyz", result.Value);
        Assert.NotNull(capturedBody);
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange", capturedBody);
        Assert.Contains("subject_token=orig-user-token", capturedBody);
        Assert.Contains("audience=hemou-internal-api", capturedBody);
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }
}
