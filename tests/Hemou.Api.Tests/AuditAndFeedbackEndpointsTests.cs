using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Domain.Conversation;
using Hemou.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class AuditAndFeedbackEndpointsTests(ApiPostgresFixture postgres)
{
    [Theory]
    [InlineData("Reader")]
    [InlineData("Engineer")]
    [InlineData("DocumentController")]
    [InlineData("Approver")]
    public async Task AuditEndpoints_NonAdminRoles_Return403(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken($"user-{role.ToLowerInvariant()}", [role]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        foreach (var path in new[] { "/api/audit", "/api/audit/export?format=json", "/api/audit/export?format=csv", "/api/audit/verify" })
        {
            using var resp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
    }

    [Fact]
    public async Task AuditEndpoints_AdminRole_CanListExportAndVerify()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-1", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var listResp = await client.GetAsync("/api/audit");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        using var csvResp = await client.GetAsync("/api/audit/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, csvResp.StatusCode);
        Assert.Equal("text/csv", csvResp.Content.Headers.ContentType?.MediaType);
        var csv = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains("sequence_number,id,occurred_at_utc", csv, StringComparison.Ordinal);

        using var jsonResp = await client.GetAsync("/api/audit/export?format=json");
        Assert.Equal(HttpStatusCode.OK, jsonResp.StatusCode);
        Assert.Equal("application/json", jsonResp.Content.Headers.ContentType?.MediaType);

        using var verifyResp = await client.GetAsync("/api/audit/verify");
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
    }

    [Fact]
    public async Task FeedbackEndpoint_PersistsAssistantFeedback_AndRejectsInvalidRating()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var userSub = "reader-feedback-1";
        var ownerPrincipal = $"user:{userSub}";
        var token = TestJwtTokenIssuer.IssueToken(userSub, ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Seed conversation + assistant message via repository
        Guid assistantMsgId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<Hemou.Application.Common.IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<IConversationRepository>();
            await uow.BeginAsync();
            var conv = Conversation.Create(Guid.NewGuid(), ownerPrincipal, "Feedback test");
            conv.AppendUserMessage(ownerPrincipal, Guid.NewGuid(), "What is the valve pressure?");
            var chunkId = Guid.NewGuid();
            var assistantMsg = conv.AppendAssistantMessage(
                ownerPrincipal,
                Guid.NewGuid(),
                "The valve pressure is 10 bar.",
                [new Citation(chunkId, Guid.NewGuid(), "Doc 1", null, "A", "1.1", 1, null, null, null, null, "10 bar")],
                new HashSet<Guid> { chunkId });
            assistantMsgId = assistantMsg.Id;
            repo.Add(conv);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // Invalid rating -> 400
        using var badResp = await client.PostAsJsonAsync(
            $"/api/chat/messages/{assistantMsgId}/feedback",
            new { rating = "InvalidRating", reasonTag = "wrong" });
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        // Valid rating -> 200
        using var okResp = await client.PostAsJsonAsync(
            $"/api/chat/messages/{assistantMsgId}/feedback",
            new { rating = "ThumbsUp", reasonTag = "accurate", comment = "Clear citation" });
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        var count = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM conversation.message_feedback WHERE message_id = @msgId AND rating = 'ThumbsUp';",
            new { msgId = assistantMsgId });
        Assert.Equal(1, count);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> ConfigureFactory(HemouApiFactory baseFactory) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });
}
