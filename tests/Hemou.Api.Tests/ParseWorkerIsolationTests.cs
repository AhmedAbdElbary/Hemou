using System.Net;
using System.Text;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class ParseWorkerIsolationTests(ApiPostgresFixture postgres)
{
    [Fact]
    public async Task KillingParseWorkerMidParse_NeverTakesDownLiveApi_AndSubsequentParseSucceeds()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });
        using var apiClient = factory.CreateClient();

        // Confirm API is healthy before worker kill
        var preHealth = await apiClient.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, preHealth.StatusCode);

        var workerClient = new IsolatedParseWorkerClient(
            Options.Create(new ParsingOptions { WorkerTimeoutSeconds = 30 }),
            Options.Create(new ArchiveOptions()),
            Options.Create(new FormatRegistryOptions { DefaultMaxBytes = 52_428_800, ParseTimeoutSeconds = 30, MaxPages = 500, SniffHeadBytes = 512 }),
            NullLogger<IsolatedParseWorkerClient>.Instance);

        var format = new FormatDefinition("structured", [".json"], ["application/json"], true, null, "StructuredData");
        await using var hangStream = new MemoryStream(Encoding.UTF8.GetBytes("""{"ok":true}"""));
        var readyFile = Path.Combine(Path.GetTempPath(), $"hemou-pw-ready-{Guid.NewGuid():N}.txt");

        var readyObserved = false;
        try
        {
            var workerTask = workerClient.RunWorkerAsync(
                hangStream,
                new ParseRequest("hang.json", format),
                environmentOverrides: new Dictionary<string, string>
                {
                    ["HEMOU_PARSEWORKER_TEST_READY_FILE"] = readyFile,
                    ["HEMOU_PARSEWORKER_TEST_HANG_MS"] = "30000"
                },
                onStarted: proc => _ = Task.Run(async () =>
                {
                    for (var i = 0; i < 200 && !File.Exists(readyFile); i++)
                        await Task.Delay(25);
                    readyObserved = File.Exists(readyFile);
                    try { proc.Kill(entireProcessTree: true); } catch { }
                }));

            // Concurrently hit live API while worker is running and being killed mid-parse
            while (!workerTask.IsCompleted)
            {
                var liveResp = await apiClient.GetAsync("/api/health");
                Assert.Equal(HttpStatusCode.OK, liveResp.StatusCode);
                await Task.Delay(50);
            }

            var killedOutcome = await workerTask;
            Assert.True(readyObserved, "ParseWorker never created ready marker inside parser dispatch before kill.");
            Assert.True(File.Exists(readyFile), "Ready marker file was not created by ParseWorker.");
            Assert.Equal(ParseStatus.Failed, killedOutcome.Outcome.Status);
        }
        finally
        {
            if (File.Exists(readyFile))
                File.Delete(readyFile);
        }

        // API remains 200 after worker kill, and subsequent parse succeeds
        var postHealth = await apiClient.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, postHealth.StatusCode);

        await using var okStream = new MemoryStream(Encoding.UTF8.GetBytes("""{"recovered":true}"""));
        var okOutcome = await workerClient.ExtractAsync(okStream, new ParseRequest("ok.json", format));
        Assert.Equal(ParseStatus.Parsed, okOutcome.Outcome.Status);
    }
}
