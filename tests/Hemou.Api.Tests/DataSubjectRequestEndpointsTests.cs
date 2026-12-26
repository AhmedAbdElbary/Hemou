using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Hemou.Api.Endpoints;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Audit;
using Hemou.Application.Identity.Privacy;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Identity;
using Hemou.Infrastructure.Outbox;
using Mediator;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Api.Tests;

public sealed class DataSubjectRequestEndpointsTests(ApiPostgresFixture postgres) : IClassFixture<ApiPostgresFixture>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task DataSubjectRequests_Unauthenticated_Returns401()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        using var getResp = await client.GetAsync("/api/privacy/data-subject-requests");
        Assert.Equal(HttpStatusCode.Unauthorized, getResp.StatusCode);

        using var postResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Export",
            subjectId = (string?)null,
            reason = (string?)null
        });
        Assert.Equal(HttpStatusCode.Unauthorized, postResp.StatusCode);
    }

    [Fact]
    public async Task DataSubjectRequests_InvalidType_Returns400()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("dsr-invalid-type-user", ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Archive",
            subjectId = (string?)null,
            reason = (string?)null
        });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task DataSubjectRequests_CrossUserNonAdmin_Returns403ForPostAndList_And404ForGetById()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var userAToken = TestJwtTokenIssuer.IssueToken("dsr-user-a", ["Reader"]);
        var userBToken = TestJwtTokenIssuer.IssueToken("dsr-user-b", ["Reader"]);

        // User B creates own export
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userBToken);
        using var createBResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Export",
            subjectId = (string?)null,
            reason = "own export"
        });
        Assert.Equal(HttpStatusCode.Accepted, createBResp.StatusCode);
        var dsrB = await createBResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(dsrB);

        // User A attempts cross-user POST, list, get-by-id, and export
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userAToken);

        using var postOther = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Export",
            subjectId = "dsr-user-b",
            reason = "snooping"
        });
        Assert.Equal(HttpStatusCode.Forbidden, postOther.StatusCode);

        using var listOther = await client.GetAsync("/api/privacy/data-subject-requests?subjectId=dsr-user-b");
        Assert.Equal(HttpStatusCode.Forbidden, listOther.StatusCode);

        using var getOther = await client.GetAsync($"/api/privacy/data-subject-requests/{dsrB.Id:D}");
        Assert.Equal(HttpStatusCode.NotFound, getOther.StatusCode);

        using var exportOther = await client.GetAsync($"/api/privacy/data-subject-requests/{dsrB.Id:D}/export");
        Assert.Equal(HttpStatusCode.NotFound, exportOther.StatusCode);
    }

    [Fact]
    public async Task SelfExport_ReturnsOnlyOwnData_AndSupportsDownload()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        const string subjectA = "dsr-export-user-a";
        const string subjectB = "dsr-export-user-b";

        await SeedSubjectDataAsync(subjectA, "User A Secret Conversation", "User A Document", "drawn_by");
        await SeedSubjectDataAsync(subjectB, "User B Secret Conversation", "User B Document", "drawn_by");

        var tokenA = TestJwtTokenIssuer.IssueToken(subjectA, ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var postResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Export",
            subjectId = (string?)null,
            reason = "GDPR Art. 15"
        });
        Assert.Equal(HttpStatusCode.Accepted, postResp.StatusCode);

        var created = await postResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal("Export", created.Type);
        Assert.Equal("Completed", created.Status);
        Assert.Equal(subjectA, created.SubjectId);

        // Also exercise DownloadDataSubjectExportQuery directly if HTTP fails, to surface any exception details
        using var downloadResp = await client.GetAsync($"/api/privacy/data-subject-requests/{created.Id:D}/export");
        if (downloadResp.StatusCode != HttpStatusCode.OK)
        {
            var body = await downloadResp.Content.ReadAsStringAsync();
            Assert.Fail($"Expected 200 OK, got {(int)downloadResp.StatusCode} {downloadResp.StatusCode}: {body}");
        }
        Assert.Equal("application/json", downloadResp.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"hemou-dsr-export-{created.Id:D}.json", downloadResp.Content.Headers.ContentDisposition?.FileNameStar ?? downloadResp.Content.Headers.ContentDisposition?.FileName ?? string.Empty, StringComparison.Ordinal);

        var exportJson = await downloadResp.Content.ReadAsStringAsync();
        Assert.Contains("User A Secret Conversation", exportJson, StringComparison.Ordinal);
        Assert.DoesNotContain("User B Secret Conversation", exportJson, StringComparison.Ordinal);

        var exportPayload = JsonSerializer.Deserialize<DataSubjectExportPayloadDto>(exportJson, JsonOptions);
        Assert.NotNull(exportPayload);
        Assert.Equal(subjectA, exportPayload.SubjectId);
        Assert.Single(exportPayload.Conversations);
        Assert.NotEmpty(exportPayload.Documents);
        Assert.NotEmpty(exportPayload.AuditEntries);
    }

    [Fact]
    public async Task ExportDownload_WhenExpired_Returns410Gone()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        const string subject = "dsr-expired-user";
        var token = TestJwtTokenIssuer.IssueToken(subject, ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var postResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Export",
            subjectId = (string?)null,
            reason = (string?)null
        });
        Assert.Equal(HttpStatusCode.Accepted, postResp.StatusCode);
        var created = await postResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(created);

        // Age the completed_at_utc beyond default 24 hours
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                "UPDATE identity.data_subject_requests SET completed_at_utc = now() - interval '25 hours' WHERE id = @Id;",
                new { created.Id });
        }

        using var downloadResp = await client.GetAsync($"/api/privacy/data-subject-requests/{created.Id:D}/export");
        Assert.Equal(HttpStatusCode.Gone, downloadResp.StatusCode);
    }

    [Fact]
    public async Task AdminDelete_ForAnotherUser_AuditsAction_DeletesRedactsPseudonymizesRetainsBlobs_KeepsChainValid_AndIsIdempotent()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:DocumentIntelligence:Types:0:Name", "CustomCert");
            builder.UseSetting("Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name", "custom_witness_name");
            builder.UseSetting("Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:DataType", "String");
            builder.UseSetting("Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:IsPersonalData", "true");
        });
        using var client = factory.CreateClient();

        const string targetUser = "b7a1f3c2-9d4e-4b8a-9123-000000000042";
        const string targetAlias = "Alice Mercer";
        const string adminUser = "dsr-admin-operator";

        var seeded = await SeedSubjectDataAsync(
            targetUser,
            "Target Conv",
            "Target Doc",
            "custom_witness_name",
            piiValueOverride: targetAlias);

        var adminToken = TestJwtTokenIssuer.IssueToken(adminUser, ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using var postResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Delete",
            subjectId = targetUser,
            reason = "GDPR Art. 17 erasure",
            subjectAliases = new[] { targetAlias, "xy" }
        });
        Assert.Equal(HttpStatusCode.Accepted, postResp.StatusCode);

        var created = await postResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal("Delete", created.Type);
        Assert.Equal("InProgress", created.Status);
        Assert.Equal(targetUser, created.SubjectId);
        Assert.Equal(adminUser, created.RequestedBy);

        // Export on an InProgress Delete request returns 409 Conflict
        using var conflictResp = await client.GetAsync($"/api/privacy/data-subject-requests/{created.Id:D}/export");
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

        await DrainOutboxUntilCompletedAsync(factory, client, created.Id);

        // Check DSR reached Completed with all 4 steps
        using var getResp = await client.GetAsync($"/api/privacy/data-subject-requests/{created.Id:D}");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var completed = await getResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(completed);
        Assert.Equal("Completed", completed.Status);
        Assert.NotNull(completed.CompletedAtUtc);
        Assert.Equal(4, completed.CompletedSteps.Count);

        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();

            // 1. Conversation & feedback deleted
            var convCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM conversation.conversations WHERE owner_principal = @Subject;",
                new { Subject = targetUser });
            Assert.Equal(0, convCount);

            var fbCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM conversation.message_feedback WHERE user_principal = @Subject;",
                new { Subject = targetUser });
            Assert.Equal(0, fbCount);

            // 2. Workflow non-evidential deleted, evidential retained & pseudonymized
            var draftRuns = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = seeded.DraftWorkflowRunId });
            Assert.Equal(0, draftRuns);

            var evidentialRequester = await conn.ExecuteScalarAsync<string?>(
                "SELECT requester_principal FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = seeded.EvidentialWorkflowRunId });
            Assert.NotNull(evidentialRequester);
            Assert.StartsWith("dsr-erased:", evidentialRequester, StringComparison.Ordinal);

            var evidentialApprover = await conn.ExecuteScalarAsync<string?>(
                "SELECT approver_principal FROM workflow.approval_requests WHERE id = @Id;",
                new { Id = seeded.EvidentialApprovalId });
            Assert.NotNull(evidentialApprover);
            Assert.StartsWith("dsr-erased:", evidentialApprover, StringComparison.Ordinal);

            // 3. Knowledge + Retrieval PII redacted (including config-tagged field + human name alias), search no longer matches alias, blob retained
            var extractedVal = await conn.ExecuteScalarAsync<string?>(
                "SELECT value FROM knowledge.extracted_fields WHERE document_id = @DocId AND field_name = 'custom_witness_name';",
                new { DocId = seeded.DocumentId });
            Assert.Equal("[REDACTED]", extractedVal);

            var docMetaJson = await conn.ExecuteScalarAsync<string?>(
                "SELECT metadata::text FROM knowledge.documents WHERE id = @DocId;",
                new { DocId = seeded.DocumentId });
            Assert.NotNull(docMetaJson);
            Assert.DoesNotContain(targetAlias, docMetaJson, StringComparison.OrdinalIgnoreCase);

            var retrievalMetaJson = await conn.ExecuteScalarAsync<string?>(
                "SELECT metadata::text FROM retrieval.document_metadata WHERE document_id = @DocId;",
                new { DocId = seeded.DocumentId });
            Assert.NotNull(retrievalMetaJson);
            Assert.DoesNotContain(targetAlias, retrievalMetaJson, StringComparison.OrdinalIgnoreCase);

            var searchMatchCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @DocId AND tsv @@ plainto_tsquery('english', @Query);",
                new { DocId = seeded.DocumentId, Query = targetAlias });
            Assert.Equal(0, searchMatchCount);

            var blobCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM knowledge.blobs WHERE hash = @Hash;",
                new { Hash = seeded.BlobHash });
            Assert.Equal(1, blobCount);

            // 4. Audit: admin action audited, subject payloads deleted, tombstone present, and aliases never copied into audit_payloads
            var aliasInAuditPayloads = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.audit_payloads WHERE redacted_payload_json::text ILIKE @AliasPattern;",
                new { AliasPattern = $"%{targetAlias}%" });
            Assert.Equal(0, aliasInAuditPayloads);
            var adminActionAuditCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.audit_entries WHERE action_type = 'DataSubjectRequestActioned' AND actor_principal = @Admin;",
                new { Admin = adminUser });
            Assert.True(adminActionAuditCount >= 1);

            var survivingSubjectPayloads = await conn.ExecuteScalarAsync<int>(
                """
                SELECT COUNT(*)
                FROM audit.audit_payloads p
                JOIN audit.audit_entries e ON e.id = p.audit_entry_id
                WHERE e.actor_principal = @Subject;
                """,
                new { Subject = targetUser });
            Assert.Equal(0, survivingSubjectPayloads);

            var tombstoneCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.audit_entries WHERE action_type = 'AuditPayloadTombstoned' AND resource_id = @ResourceId;",
                new { ResourceId = $"dsr:{created.Id:D}" });
            Assert.Equal(1, tombstoneCount);
        }

        // VerifyAuditChainQuery remains Valid (with expired/unavailable payloads)
        using (var scope = factory.Services.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var verify = await mediator.Send(new VerifyAuditChainQuery());
            Assert.Equal(AuditChainStatus.ValidPayloadExpired, verify.Status);

            // Verify consumer idempotency on redelivery
            var consumers = scope.ServiceProvider.GetServices<IOutboxConsumer>()
                .Where(c => c.ConsumerName.Contains("dsr-deletion", StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(4, consumers.Length);

            var fakeRecord = new OutboxMessageRecord(
                999999,
                seeded.AuditEventIdForRedelivery,
                DateTimeOffset.UtcNow,
                "UserDataDeletionRequested",
                1,
                JsonSerializer.Serialize(new
                {
                    EventId = seeded.AuditEventIdForRedelivery,
                    OccurredAtUtc = DateTimeOffset.UtcNow,
                    CorrelationId = "redelivery-test",
                    RequestId = created.Id,
                    SubjectId = targetUser,
                    RequestedBy = adminUser,
                    RequestedAtUtc = DateTimeOffset.UtcNow
                }),
                "redelivery-test",
                0);

            foreach (var consumer in consumers)
            {
                await consumer.ConsumeAsync(fakeRecord);
                await consumer.ConsumeAsync(fakeRecord);
            }
        }
    }

    [Fact]
    public async Task SelfExport_WithCanonicalUserPrincipals_IncludesWorkflowsDocumentsAndAudit()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        const string subject = "dsr-canonical-export-user";
        await SeedSubjectDataAsync(subject, "Canonical Export Conv", "Canonical Export Doc", "drawn_by", canonicalPrincipals: true);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken(subject, ["Reader"]));

        using var postResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Export",
            subjectId = (string?)null,
            reason = "GDPR Art. 15"
        });
        Assert.Equal(HttpStatusCode.Accepted, postResp.StatusCode);
        var created = await postResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(created);

        using var downloadResp = await client.GetAsync($"/api/privacy/data-subject-requests/{created.Id:D}/export");
        Assert.Equal(HttpStatusCode.OK, downloadResp.StatusCode);
        var exportPayload = JsonSerializer.Deserialize<DataSubjectExportPayloadDto>(
            await downloadResp.Content.ReadAsStringAsync(),
            JsonOptions);

        Assert.NotNull(exportPayload);
        Assert.Single(exportPayload.Conversations);
        Assert.Equal(2, exportPayload.Workflows.WorkflowRuns.Count);
        Assert.Single(exportPayload.Workflows.ApprovalRequests);
        Assert.NotEmpty(exportPayload.Documents);
        Assert.NotEmpty(exportPayload.AuditEntries);
    }

    [Fact]
    public async Task SelfDelete_WithCanonicalUserPrincipals_RemovesAclGrants_PseudonymizesWorkflows_TombstonesAudit_AndInvalidatesRetrievalCache()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Caching:RetrievalCacheEnabled", "true");
        });
        using var client = factory.CreateClient();

        const string subject = "dsr-canonical-delete-user";
        const string canonical = $"user:{subject}";
        var seeded = await SeedSubjectDataAsync(subject, "Canonical Delete Conv", "Canonical Delete Doc", "drawn_by", canonicalPrincipals: true);
        var sharedDocId = await SeedSharedDocumentAsync(canonical, seeded.BlobHash);

        // Warm the retrieval cache with a result that would expose pre-redaction content.
        var cache = factory.Services.GetRequiredService<IRetrievalCache>();
        var cachedPrincipals = new[] { canonical };
        var cachedResult = new HybridSearchResult([], false, false, false);
        Assert.True(cache.TrySet("who drew it", cachedPrincipals, "f", "docs", "m", "v1", cache.CurrentEpoch, cachedResult));
        Assert.True(cache.TryGet("who drew it", cachedPrincipals, "f", "docs", "m", "v1", out _));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken(subject, ["Reader"]));

        using var postResp = await client.PostAsJsonAsync("/api/privacy/data-subject-requests", new
        {
            type = "Delete",
            subjectId = (string?)null,
            reason = "GDPR Art. 17 erasure"
        });
        Assert.Equal(HttpStatusCode.Accepted, postResp.StatusCode);
        var created = await postResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(created);

        await DrainOutboxUntilCompletedAsync(factory, client, created.Id);

        using var getResp = await client.GetAsync($"/api/privacy/data-subject-requests/{created.Id:D}");
        var completed = await getResp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
        Assert.NotNull(completed);
        Assert.Equal("Completed", completed.Status);

        Assert.False(cache.TryGet("who drew it", cachedPrincipals, "f", "docs", "m", "v1", out _));

        string[] subjectPrincipals = [subject, canonical];
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();

            Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM conversation.conversations WHERE owner_principal = ANY(@P);",
                new { P = subjectPrincipals }));
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = seeded.DraftWorkflowRunId }));
            Assert.StartsWith("dsr-erased:", await conn.ExecuteScalarAsync<string>(
                "SELECT requester_principal FROM workflow.workflow_runs WHERE id = @Id;",
                new { Id = seeded.EvidentialWorkflowRunId }), StringComparison.Ordinal);
            Assert.StartsWith("dsr-erased:", await conn.ExecuteScalarAsync<string>(
                "SELECT approver_principal FROM workflow.approval_requests WHERE id = @Id;",
                new { Id = seeded.EvidentialApprovalId }), StringComparison.Ordinal);

            // Sole-grant document: no subject principal survives; a deny-all pseudonym keeps the non-empty ACL constraint.
            foreach (var sql in new[]
            {
                "SELECT allowed_principals FROM knowledge.documents WHERE id = @Id;",
                "SELECT allowed_principals FROM retrieval.document_metadata WHERE document_id = @Id;",
                "SELECT allowed_principals FROM retrieval.chunks WHERE document_id = @Id;"
            })
            {
                var sole = await conn.ExecuteScalarAsync<string[]>(sql, new { Id = seeded.DocumentId });
                Assert.NotNull(sole);
                var principal = Assert.Single(sole);
                Assert.StartsWith("dsr-erased:", principal, StringComparison.Ordinal);

                var shared = await conn.ExecuteScalarAsync<string[]>(sql, new { Id = sharedDocId });
                Assert.NotNull(shared);
                Assert.Equal(["group:engineering"], shared);
            }

            // The erasure request's own audit trail (resource dsr:<id>) is retained as an Art. 5(2) accountability record.
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
                """
                SELECT COUNT(*)
                FROM audit.audit_payloads p
                JOIN audit.audit_entries e ON e.id = p.audit_entry_id
                WHERE e.actor_principal = ANY(@P)
                  AND e.resource_id <> @ResourceId;
                """,
                new { P = subjectPrincipals, ResourceId = $"dsr:{created.Id:D}" }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.audit_entries WHERE action_type = 'UserDataDeletionRequested' AND resource_id = @ResourceId;",
                new { ResourceId = $"dsr:{created.Id:D}" }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.audit_entries WHERE action_type = 'AuditPayloadTombstoned' AND resource_id = @ResourceId;",
                new { ResourceId = $"dsr:{created.Id:D}" }));
        }

        using var scope = factory.Services.CreateScope();
        var verify = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new VerifyAuditChainQuery());
        Assert.Equal(AuditChainStatus.ValidPayloadExpired, verify.Status);
    }

    [Fact]
    public async Task DsrRetentionWorker_PurgesOnlyFinishedRequestsOlderThanRetention()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        Guid oldCompleted = Guid.NewGuid(), oldFailed = Guid.NewGuid(), oldInProgress = Guid.NewGuid(), recentCompleted = Guid.NewGuid();
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                INSERT INTO identity.data_subject_requests (id, subject_id, request_type, status, requested_by, requested_at_utc, completed_at_utc)
                VALUES
                    (@OldCompleted, 'dsr-retention-user', 'Export', 'Completed', 'dsr-retention-user', now() - interval '400 days', now() - interval '400 days'),
                    (@OldFailed, 'dsr-retention-user', 'Delete', 'Failed', 'dsr-retention-user', now() - interval '400 days', NULL),
                    (@OldInProgress, 'dsr-retention-user', 'Delete', 'InProgress', 'dsr-retention-user', now() - interval '400 days', NULL),
                    (@RecentCompleted, 'dsr-retention-user', 'Export', 'Completed', 'dsr-retention-user', now() - interval '10 days', now() - interval '10 days');
                """,
                new { OldCompleted = oldCompleted, OldFailed = oldFailed, OldInProgress = oldInProgress, RecentCompleted = recentCompleted });
        }

        var worker = factory.Services.GetRequiredService<DsrRetentionWorker>();
        await worker.PurgeExpiredRequestsAsync();

        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            var remaining = (await conn.QueryAsync<Guid>(
                "SELECT id FROM identity.data_subject_requests WHERE id = ANY(@Ids);",
                new { Ids = new[] { oldCompleted, oldFailed, oldInProgress, recentCompleted } })).ToHashSet();

            Assert.DoesNotContain(oldCompleted, remaining);
            Assert.DoesNotContain(oldFailed, remaining);
            Assert.Contains(oldInProgress, remaining);
            Assert.Contains(recentCompleted, remaining);
        }
    }

    private async Task<Guid> SeedSharedDocumentAsync(string subjectPrincipal, string blobHash)
    {
        var docId = Guid.NewGuid();
        string[] principals = [subjectPrincipal, "group:engineering"];

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.documents (
                id, source, external_id, title, file_name, extension,
                declared_mime_type, detected_mime_type, size_bytes, blob_hash, content_hash,
                level, status, document_type, metadata, allowed_principals
            ) VALUES (
                @Id, 'upload', @ExtId, 'Shared Doc', 'shared.pdf', '.pdf',
                'application/pdf', 'application/pdf', 128, @BlobHash, @ContentHash,
                'L3', 'Indexed', 'Drawing', '{}'::jsonb, @Principals
            );

            INSERT INTO retrieval.document_metadata (
                document_id, source, title, document_type, is_current_revision, allowed_principals, metadata
            ) VALUES (@Id, 'upload', 'Shared Doc', 'Drawing', true, @Principals, '{}'::jsonb);

            INSERT INTO retrieval.chunks (
                id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count
            ) VALUES (@ChunkId, @Id, 0, 'Shared engineering drawing.', '{}'::jsonb, 'nomic-embed-text', @Principals, 'docs', 4);
            """,
            new
            {
                Id = docId,
                ExtId = docId.ToString("N"),
                BlobHash = blobHash,
                ContentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                Principals = principals,
                ChunkId = Guid.NewGuid()
            });

        return docId;
    }

    private async Task<SeededData> SeedSubjectDataAsync(
        string subjectId,
        string conversationTitle,
        string documentTitle,
        string piiFieldName,
        string? piiValueOverride = null,
        bool canonicalPrincipals = false)
    {
        var piiValue = piiValueOverride ?? subjectId;
        var stored = canonicalPrincipals ? $"user:{subjectId}" : subjectId;
        var aclPrincipals = canonicalPrincipals ? new[] { stored } : new[] { subjectId, "role:Admin" };
        var convId = Guid.NewGuid();
        var msgId = Guid.NewGuid();
        var fbId = Guid.NewGuid();
        var draftRunId = Guid.NewGuid();
        var evidentialRunId = Guid.NewGuid();
        var evidentialApprovalId = Guid.NewGuid();
        var docId = Guid.NewGuid();
        var chunkId = Guid.NewGuid();
        var blobHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var auditEntryId = Guid.NewGuid();
        var redeliveryEventId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await conn.ExecuteAsync(
            "INSERT INTO conversation.conversations (id, owner_principal, title) VALUES (@Id, @Owner, @Title);",
            new { Id = convId, Owner = stored, Title = conversationTitle },
            tx);

        await conn.ExecuteAsync(
            "INSERT INTO conversation.messages (id, conversation_id, role, content) VALUES (@Id, @ConvId, 'user', @Content);",
            new { Id = msgId, ConvId = convId, Content = $"Hello from {subjectId}" },
            tx);

        await conn.ExecuteAsync(
            "INSERT INTO conversation.message_feedback (id, message_id, user_principal, rating, comment) VALUES (@Id, @MsgId, @User, 'ThumbsUp', 'Helpful');",
            new { Id = fbId, MsgId = msgId, User = stored },
            tx);

        await conn.ExecuteAsync(
            "INSERT INTO workflow.workflow_runs (id, conversation_id, requester_principal, status) VALUES (@Id, @ConvId, @Req, 'Running');",
            new { Id = draftRunId, ConvId = convId, Req = stored },
            tx);

        await conn.ExecuteAsync(
            "INSERT INTO workflow.workflow_runs (id, conversation_id, requester_principal, status) VALUES (@Id, @ConvId, @Req, 'Completed');",
            new { Id = evidentialRunId, ConvId = convId, Req = stored },
            tx);

        await conn.ExecuteAsync(
            """
            INSERT INTO workflow.approval_requests (
                id, workflow_run_id, tool_name, target_resource, requester_principal, approver_principal,
                status, idempotency_key, payload_hash, expires_at
            ) VALUES (
                @Id, @RunId, 'create_change_request', 'doc:1', 'other-user', @Approver,
                'Executed', @Key, @Hash, now() + interval '1 day'
            );
            """,
            new
            {
                Id = evidentialApprovalId,
                RunId = evidentialRunId,
                Approver = stored,
                Key = $"idem-{evidentialApprovalId:N}",
                Hash = new string('a', 64)
            },
            tx);

        await conn.ExecuteAsync(
            "INSERT INTO knowledge.blobs (hash, size_bytes, mime_type, reference_count) VALUES (@Hash, 128, 'application/pdf', 1);",
            new { Hash = blobHash },
            tx);

        var metaJson = JsonSerializer.Serialize(new Dictionary<string, string> { [piiFieldName] = piiValue });
        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.documents (
                id, source, external_id, title, file_name, extension,
                declared_mime_type, detected_mime_type, size_bytes, blob_hash, content_hash,
                level, status, document_type, metadata, allowed_principals
            ) VALUES (
                @Id, 'upload', @ExtId, @Title, 'test.pdf', '.pdf',
                'application/pdf', 'application/pdf', 128, @BlobHash, @BlobHash,
                'L3', 'Indexed', 'Drawing', CAST(@Meta AS jsonb), @Principals
            );
            """,
            new
            {
                Id = docId,
                ExtId = docId.ToString("N"),
                Title = documentTitle,
                BlobHash = blobHash,
                Meta = metaJson,
                Principals = aclPrincipals
            },
            tx);

        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.extracted_fields (
                id, document_id, field_name, value, normalized_value, confidence, method,
                page, page_width_pdf_units, page_height_pdf_units, bbox, is_personal_data, extractor_version
            ) VALUES (
                @Id, @DocId, @FieldName, @Value, @Value, 0.95, 'Regex',
                1, 612, 792, '{}'::jsonb, true, '1.0'
            );
            """,
            new { Id = Guid.NewGuid(), DocId = docId, FieldName = piiFieldName, Value = piiValue },
            tx);

        await conn.ExecuteAsync(
            """
            INSERT INTO retrieval.document_metadata (
                document_id, source, title, document_type, is_current_revision, allowed_principals, metadata
            ) VALUES (
                @DocId, 'upload', @Title, 'Drawing', true, @Principals, CAST(@Meta AS jsonb)
            );
            """,
            new { DocId = docId, Title = documentTitle, Principals = aclPrincipals, Meta = metaJson },
            tx);

        await conn.ExecuteAsync(
            """
            INSERT INTO retrieval.chunks (
                id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count
            ) VALUES (
                @Id, @DocId, 0, @Content, '{}'::jsonb, 'nomic-embed-text', @Principals, 'docs', 10
            );
            """,
            new
            {
                Id = chunkId,
                DocId = docId,
                Content = $"Drawing prepared by {piiValue} for inspection.",
                Principals = aclPrincipals
            },
            tx);

        // Append a valid audit entry for this subject so we can verify its payload gets deleted
        await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(@LockKey);", new { LockKey = AuditOutboxConsumer.ChainAdvisoryLockKey }, tx);
        var head = await conn.QuerySingleAsync<(long SequenceNumber, string EntryHash)>(
            "SELECT sequence_number AS SequenceNumber, entry_hash AS EntryHash FROM audit.audit_entries ORDER BY sequence_number DESC LIMIT 1;",
            transaction: tx);
        var payloadJson = JsonSerializer.Serialize(new { ActorPrincipal = stored, Action = "TestAction" });
        var digest = AuditCanonicalSerializer.ComputePayloadDigest(payloadJson);
        var entry = AuditEntry.AppendNext(
            head.SequenceNumber + 1,
            new AuditEntryId(auditEntryId),
            DateTimeOffset.UtcNow,
            stored,
            "SubjectTestAction",
            Guid.NewGuid().ToString("D"),
            $"user:{subjectId}",
            null,
            digest,
            new ChainHash(head.EntryHash));

        await conn.ExecuteAsync(
            """
            INSERT INTO audit.audit_entries (
                sequence_number, id, occurred_at, actor_principal, action_type, correlation_id,
                resource_id, source_event_id, payload_digest, prev_hash, entry_hash, chain_version
            ) VALUES (
                @SequenceNumber, @Id, @OccurredAtUtc, @ActorPrincipal, @ActionType, @CorrelationId,
                @ResourceId, @SourceEventId, @PayloadDigest, @PrevHash, @EntryHash, @ChainVersion
            );
            """,
            new
            {
                entry.SequenceNumber,
                Id = entry.Id.Value,
                entry.OccurredAtUtc,
                entry.ActorPrincipal,
                entry.ActionType,
                entry.CorrelationId,
                entry.ResourceId,
                entry.SourceEventId,
                PayloadDigest = entry.PayloadDigest.Value,
                PrevHash = entry.PrevHash.Value,
                EntryHash = entry.EntryHash.Value,
                entry.ChainVersion
            },
            tx);

        await conn.ExecuteAsync(
            "INSERT INTO audit.audit_payloads (audit_entry_id, redacted_payload_json, expires_at) VALUES (@Id, CAST(@Json AS jsonb), now() + interval '7 days');",
            new { Id = entry.Id.Value, Json = payloadJson },
            tx);

        await tx.CommitAsync();

        return new SeededData(draftRunId, evidentialRunId, evidentialApprovalId, docId, blobHash, redeliveryEventId);
    }

    private WebApplicationFactory<Program> ConfigureFactory(HemouApiFactory baseFactory) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });

    // The hosted OutboxDispatcherService runs concurrently and may hold SKIP LOCKED leases on rows,
    // so a manual dispatch can skip them. Keep dispatching until the DSR completes and no
    // retryable outbox row remains, regardless of which dispatcher processes it.
    private async Task DrainOutboxUntilCompletedAsync(WebApplicationFactory<Program> factory, HttpClient client, Guid requestId)
    {
        var dispatcher = factory.Services.GetServices<IHostedService>()
            .OfType<OutboxDispatcherService>()
            .Single();
        var maxRetryAttempts = factory.Services.GetRequiredService<IOptions<OutboxOptions>>().Value.MaxRetryAttempts;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        string? lastStatus = null;
        long pending = -1;

        while (DateTimeOffset.UtcNow < deadline)
        {
            await dispatcher.DispatchBatchAsync();

            using var resp = await client.GetAsync($"/api/privacy/data-subject-requests/{requestId:D}");
            resp.EnsureSuccessStatusCode();
            var dsr = await resp.Content.ReadFromJsonAsync<DataSubjectRequestResponse>(JsonOptions);
            lastStatus = dsr?.Status;

            await using var conn = new NpgsqlConnection(postgres.ConnectionString);
            pending = await conn.ExecuteScalarAsync<long>(
                "SELECT count(*) FROM hemou_meta.outbox_messages WHERE processed_at IS NULL AND attempt_count < @Max;",
                new { Max = maxRetryAttempts });

            if (lastStatus == "Completed" && pending == 0)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"DSR {requestId:D} did not complete with a drained outbox within 60s (status={lastStatus}, pendingOutbox={pending}).");
    }

    private sealed record SeededData(
        Guid DraftWorkflowRunId,
        Guid EvidentialWorkflowRunId,
        Guid EvidentialApprovalId,
        Guid DocumentId,
        string BlobHash,
        Guid AuditEventIdForRedelivery);
}
