using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Admin;
using Hemou.Application.Audit;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Outbox;
using Mediator;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class AccessReviewEndpointsTests(ApiPostgresFixture postgres)
{
    [Fact]
    public async Task AccessReview_Unauthenticated_Returns401()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync("/api/admin/access-review");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Theory]
    [InlineData("Reader")]
    [InlineData("Engineer")]
    [InlineData("DocumentController")]
    [InlineData("Approver")]
    public async Task AccessReview_NonAdminRoles_Return403(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken($"user-{role.ToLowerInvariant()}", [role]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync("/api/admin/access-review");
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);

        using var csvResp = await client.GetAsync("/api/admin/access-review?format=csv");
        Assert.Equal(HttpStatusCode.Forbidden, csvResp.StatusCode);
    }

    [Fact]
    public async Task AccessReview_WhenDisabled_Returns404()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Compliance:AccessReviewExportEnabled", "false");
        });
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-disabled-check", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync("/api/admin/access-review");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task AccessReview_InvalidFormat_Returns400()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-bad-format", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync("/api/admin/access-review?format=xml");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task AccessReview_AdminRole_ReturnsReport_AuditsExport_AndKeepsChainValid()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        const string adminSub = "admin-access-review-1";
        var token = TestJwtTokenIssuer.IssueToken(adminSub, ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync("/api/admin/access-review");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/json", resp.Content.Headers.ContentType?.MediaType);

        var json = await resp.Content.ReadAsStringAsync();
        var report = JsonSerializer.Deserialize<AccessReviewReportDto>(
            json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(report);
        Assert.Equal(adminSub, report.GeneratedBy);
        Assert.Equal("1.0", report.RetentionPolicyVersion);
        Assert.Equal(5, report.RolePermissionMatrix.Items.Count);
        Assert.NotNull(report.PrincipalAclGrants);
        Assert.NotNull(report.ObservedPrincipals);

        // Dispatch outbox so AccessReviewExportedV1 is recorded into audit.audit_entries
        var dispatcher = factory.Services.GetServices<IHostedService>()
            .OfType<OutboxDispatcherService>()
            .Single();
        await dispatcher.DispatchBatchAsync();

        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            var count = await conn.ExecuteScalarAsync<int>(
                """
                SELECT COUNT(*)
                FROM audit.audit_entries
                WHERE action_type = 'AccessReviewExported'
                  AND actor_principal = @Actor;
                """,
                new { Actor = adminSub });
            Assert.True(count >= 1, "Expected AccessReviewExported entry in audit.audit_entries.");
        }

        using (var scope = factory.Services.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var verify = await mediator.Send(new VerifyAuditChainQuery());
            Assert.Equal(AuditChainStatus.Valid, verify.Status);
        }
    }

    [Fact]
    public async Task AccessReview_AdminRole_CsvFormat_ReturnsValidCsv()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-access-review-csv", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync("/api/admin/access-review?format=csv");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/csv", resp.Content.Headers.ContentType?.MediaType);

        var csv = await resp.Content.ReadAsStringAsync();
        Assert.Contains("section,subject_or_role,grant_or_policy,target_or_sources", csv, StringComparison.Ordinal);
        Assert.Contains("RolePermissionMatrix,Admin,", csv, StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> ConfigureFactory(HemouApiFactory baseFactory) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });
}
