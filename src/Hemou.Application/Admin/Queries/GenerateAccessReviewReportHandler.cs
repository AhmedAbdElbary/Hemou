using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class GenerateAccessReviewReportHandler(
    IAccessReviewReadStore readStore,
    ICurrentUserAccessor currentUserAccessor,
    IComplianceSettingsProvider complianceSettingsProvider,
    IIntegrationEventOutbox? outbox = null,
    IDomainEventDispatcher? domainEventDispatcher = null)
    : IQueryHandler<GenerateAccessReviewReportQuery, Result<AccessReviewExportResult>>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public async ValueTask<Result<AccessReviewExportResult>> Handle(
        GenerateAccessReviewReportQuery query,
        CancellationToken cancellationToken)
    {
        var settings = complianceSettingsProvider.GetSettings();
        if (!settings.AccessReviewExportEnabled)
        {
            return Result.Failure<AccessReviewExportResult>(
                new DomainError("compliance.access_review_disabled", "Access review report export is disabled."));
        }

        var currentUser = currentUserAccessor.GetCurrentUser();
        if (currentUser is not null && !currentUser.HasRole(HemouRole.Admin))
        {
            return Result.Failure<AccessReviewExportResult>(
                new DomainError("compliance.forbidden", "Admin role is required to export access review reports."));
        }

        var generatedBy = currentUser?.Subject ?? "system";
        var generatedAtUtc = DateTimeOffset.UtcNow;

        var roles = BuildRolePermissionMatrix();
        var aclGrants = await readStore.ListPrincipalAclGrantsAsync(cancellationToken);
        var observedPrincipals = await readStore.ListObservedPrincipalsAsync(cancellationToken);

        var snapshot = new AccessReviewSnapshot(
            generatedAtUtc,
            generatedBy,
            settings.RetentionPolicyVersion,
            roles.Count,
            aclGrants.Count,
            observedPrincipals.Count);

        var report = new AccessReviewReportDto(
            snapshot.GeneratedAtUtc,
            snapshot.GeneratedBy,
            snapshot.RetentionPolicyVersion,
            new AccessReviewRoleMatrixSectionDto(
                "Static RBAC role-to-policy and capability matrix enforced by Hemou API authorization policies.",
                "Code policy definition (IdentityServiceRegistration / HemouAuthorizationPolicies). Authoritative user-to-role assignments reside in the external OIDC IdP (Keycloak realm_access.roles); Hemou has no local user-password store.",
                roles),
            new AccessReviewAclGrantsSectionDto(
                "Persisted principal-to-resource ACL grants across ingestion sources, document ACLs/overrides, and code repositories.",
                "PostgreSQL tables: hemou_meta.admin_sources (allowed_principals), knowledge.documents (allowed_principals, acl_overridden), retrieval.code_repository_acls (allowed_principals).",
                aclGrants),
            new AccessReviewObservedPrincipalsSectionDto(
                "Principals observed in persisted audit, workflow, approval, conversation, and ACL-override records with activity timestamps and action-inferred role evidence.",
                "PostgreSQL tables: audit.audit_entries, workflow.approval_requests, workflow.workflow_runs, conversation.conversations, knowledge.documents (acl_overridden_by). Role evidence is inferred from persisted actions only and is not an authoritative IdP role roster.",
                observedPrincipals));

        var formatName = query.Format == AccessReviewExportFormat.Csv ? "csv" : "json";

        if (domainEventDispatcher is not null)
        {
            await domainEventDispatcher.DispatchAsync(
                [
                    new AccessReviewExported(
                        snapshot.GeneratedBy,
                        formatName,
                        snapshot.RetentionPolicyVersion,
                        snapshot.RoleCount,
                        snapshot.PrincipalAclGrantCount,
                        snapshot.ObservedPrincipalCount,
                        snapshot.GeneratedAtUtc)
                ],
                cancellationToken);
        }

        if (outbox is not null)
        {
            var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D");
            await outbox.PersistImmediateAsync(
                new AccessReviewExportedV1(
                    Guid.NewGuid(),
                    snapshot.GeneratedAtUtc,
                    correlationId,
                    snapshot.GeneratedBy,
                    formatName,
                    snapshot.RetentionPolicyVersion,
                    snapshot.RoleCount,
                    snapshot.PrincipalAclGrantCount,
                    snapshot.ObservedPrincipalCount),
                cancellationToken);
        }

        if (query.Format == AccessReviewExportFormat.Csv)
        {
            var csv = BuildCsv(report);
            return Result.Success(new AccessReviewExportResult("text/csv", "access-review-report.csv", csv));
        }

        var json = JsonSerializer.Serialize(report, JsonOptions);
        return Result.Success(new AccessReviewExportResult("application/json", "access-review-report.json", json));
    }

    private static IReadOnlyList<RolePermissionEntryDto> BuildRolePermissionMatrix() =>
    [
        new(
            nameof(HemouRole.Reader),
            ["RequireReader"],
            ["GET /api/me", "GET /api/knowledge/documents*", "POST /api/retrieval/*", "GET|POST|PATCH|DELETE /api/chat/*"],
            "Read, search, and chat over ACL-authorized documents and own conversations."),
        new(
            nameof(HemouRole.Engineer),
            ["RequireReader", "RequireEngineer"],
            ["POST /api/workflows/tools/invoke", "GET /api/code/*", "GET /api/api-contracts/*", "GET /api/service-graph/*"],
            "Includes Reader capabilities plus read-only workflow tool execution and Track B code/service-graph queries."),
        new(
            nameof(HemouRole.DocumentController),
            ["RequireReader", "RequireDocumentController"],
            ["POST /api/ingestion/*", "POST /api/knowledge/documents/reprocess", "PUT /api/knowledge/documents/{id}/acl", "GET|POST /api/review/*"],
            "Includes Reader capabilities plus document ingestion, reprocessing, review resolution, and document ACL override management."),
        new(
            nameof(HemouRole.Approver),
            ["RequireReader", "RequireApprover"],
            ["GET /api/approvals/*", "POST /api/approvals/{id}/decide"],
            "Includes Reader capabilities plus human-in-the-loop workflow approval decisions (with separation-of-duties enforcement)."),
        new(
            nameof(HemouRole.Admin),
            ["RequireReader", "RequireEngineer", "RequireDocumentController", "RequireApprover", "RequireAdmin"],
            ["GET|PUT|POST /api/admin/*", "GET /api/audit/*", "GET|POST /api/eval/*", "GET /api/admin/access-review"],
            "Full administrative access across all policies. Per ADR 0008, Admin does NOT bypass document-level ACLs on content reads.")
    ];

    private static string BuildCsv(AccessReviewReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("section,subject_or_role,grant_or_policy,target_or_sources,count,detail,timestamp_utc,generated_at_utc,generated_by,retention_policy_version");

        var genAt = report.GeneratedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        foreach (var r in report.RolePermissionMatrix.Items)
        {
            AppendCsvRow(
                sb,
                "RolePermissionMatrix",
                r.Role,
                string.Join(";", r.Policies),
                string.Join(";", r.Capabilities),
                r.Capabilities.Count.ToString(CultureInfo.InvariantCulture),
                r.Notes,
                string.Empty,
                genAt,
                report.GeneratedBy,
                report.RetentionPolicyVersion);
        }

        foreach (var g in report.PrincipalAclGrants.Items)
        {
            AppendCsvRow(
                sb,
                "PrincipalAclGrants",
                g.Principal,
                g.GrantType,
                g.Target,
                g.ResourceCount.ToString(CultureInfo.InvariantCulture),
                g.Detail,
                g.UpdatedAtUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                genAt,
                report.GeneratedBy,
                report.RetentionPolicyVersion);
        }

        foreach (var p in report.ObservedPrincipals.Items)
        {
            AppendCsvRow(
                sb,
                "ObservedPrincipals",
                p.Principal,
                p.ObservedRoleEvidence,
                string.Join(";", p.ObservedSources),
                p.ActivityCount.ToString(CultureInfo.InvariantCulture),
                report.ObservedPrincipals.Source,
                p.LastSeenAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                genAt,
                report.GeneratedBy,
                report.RetentionPolicyVersion);
        }

        return sb.ToString();
    }

    private static void AppendCsvRow(
        StringBuilder sb,
        string section,
        string subjectOrRole,
        string grantOrPolicy,
        string targetOrSources,
        string count,
        string detail,
        string timestampUtc,
        string generatedAtUtc,
        string generatedBy,
        string retentionPolicyVersion)
    {
        sb.Append(EscapeCsv(section)).Append(',');
        sb.Append(EscapeCsv(subjectOrRole)).Append(',');
        sb.Append(EscapeCsv(grantOrPolicy)).Append(',');
        sb.Append(EscapeCsv(targetOrSources)).Append(',');
        sb.Append(EscapeCsv(count)).Append(',');
        sb.Append(EscapeCsv(detail)).Append(',');
        sb.Append(EscapeCsv(timestampUtc)).Append(',');
        sb.Append(EscapeCsv(generatedAtUtc)).Append(',');
        sb.Append(EscapeCsv(generatedBy)).Append(',');
        sb.AppendLine(EscapeCsv(retentionPolicyVersion));
    }

    private static string EscapeCsv(string value)
    {
        var neutralized = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? $"'{value}"
            : value;

        if (neutralized.Contains(',') || neutralized.Contains('"') || neutralized.Contains('\n') || neutralized.Contains('\r'))
            return $"\"{neutralized.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

        return neutralized;
    }
}
