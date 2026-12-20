using Dapper;
using Hemou.Application.Admin;
using Hemou.Infrastructure.Admin.Rows;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Admin;

public sealed class AccessReviewReadStore(IDbConnectionFactory connectionFactory) : IAccessReviewReadStore
{
    public async Task<IReadOnlyList<PrincipalAclGrantDto>> ListPrincipalAclGrantsAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                p AS Principal,
                'SourceDefault' AS GrantType,
                s.name AS Target,
                1 AS ResourceCount,
                s.kind || CASE WHEN s.enabled THEN ' (enabled)' ELSE ' (disabled)' END AS Detail,
                s.updated_at AS UpdatedAtUtc
            FROM hemou_meta.admin_sources s
            CROSS JOIN LATERAL unnest(s.allowed_principals) AS p

            UNION ALL

            SELECT
                p AS Principal,
                CASE WHEN d.acl_overridden THEN 'DocumentAclOverride' ELSE 'DocumentAcl' END AS GrantType,
                CASE WHEN d.acl_overridden THEN 'overridden-documents' ELSE 'documents' END AS Target,
                COUNT(*)::int AS ResourceCount,
                CASE WHEN d.acl_overridden
                     THEN 'Explicit document ACL override'
                     ELSE 'Inherited or default document ACL'
                END AS Detail,
                MAX(COALESCE(d.acl_overridden_at, d.updated_at)) AS UpdatedAtUtc
            FROM knowledge.documents d
            CROSS JOIN LATERAL unnest(d.allowed_principals) AS p
            WHERE d.status <> 'Deleted'
            GROUP BY p, d.acl_overridden

            UNION ALL

            SELECT
                p AS Principal,
                'CodeRepository' AS GrantType,
                r.repository_id::text AS Target,
                1 AS ResourceCount,
                'acl_version=' || r.acl_version::text AS Detail,
                r.updated_at AS UpdatedAtUtc
            FROM retrieval.code_repository_acls r
            CROSS JOIN LATERAL unnest(r.allowed_principals) AS p

            ORDER BY Principal ASC, GrantType ASC, Target ASC;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<PrincipalAclGrantRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows
            .Select(r => new PrincipalAclGrantDto(
                r.Principal,
                r.GrantType,
                r.Target,
                r.ResourceCount,
                r.Detail,
                r.UpdatedAtUtc))
            .ToArray();
    }

    public async Task<IReadOnlyList<ObservedPrincipalDto>> ListObservedPrincipalsAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            WITH observed AS (
                SELECT
                    actor_principal AS principal,
                    'audit.audit_entries' AS source_name,
                    NULL::text AS role_hint,
                    occurred_at AS seen_at
                FROM audit.audit_entries

                UNION ALL

                SELECT
                    requester_principal AS principal,
                    'workflow.approval_requests(requester)' AS source_name,
                    NULL::text AS role_hint,
                    created_at AS seen_at
                FROM workflow.approval_requests

                UNION ALL

                SELECT
                    approver_principal AS principal,
                    'workflow.approval_requests(approver)' AS source_name,
                    'Approver or Admin (observed approving)' AS role_hint,
                    COALESCE(decided_at, created_at) AS seen_at
                FROM workflow.approval_requests
                WHERE approver_principal IS NOT NULL

                UNION ALL

                SELECT
                    executor_principal AS principal,
                    'workflow.approval_requests(executor)' AS source_name,
                    NULL::text AS role_hint,
                    COALESCE(executed_at, created_at) AS seen_at
                FROM workflow.approval_requests
                WHERE executor_principal IS NOT NULL

                UNION ALL

                SELECT
                    requester_principal AS principal,
                    'workflow.workflow_runs' AS source_name,
                    NULL::text AS role_hint,
                    updated_at AS seen_at
                FROM workflow.workflow_runs

                UNION ALL

                SELECT
                    owner_principal AS principal,
                    'conversation.conversations' AS source_name,
                    NULL::text AS role_hint,
                    updated_at AS seen_at
                FROM conversation.conversations

                UNION ALL

                SELECT
                    acl_overridden_by AS principal,
                    'knowledge.documents(acl_overridden_by)' AS source_name,
                    'DocumentController or Admin (observed overriding ACL)' AS role_hint,
                    COALESCE(acl_overridden_at, updated_at) AS seen_at
                FROM knowledge.documents
                WHERE acl_overridden_by IS NOT NULL
            )
            SELECT
                principal AS Principal,
                ARRAY_AGG(DISTINCT source_name ORDER BY source_name) AS ObservedSources,
                COALESCE(
                    NULLIF(STRING_AGG(DISTINCT role_hint, '; ') FILTER (WHERE role_hint IS NOT NULL), ''),
                    'None persisted (roles are supplied at runtime via OIDC JWT claims)'
                ) AS ObservedRoleEvidence,
                COUNT(*)::int AS ActivityCount,
                MAX(seen_at) AS LastSeenAtUtc
            FROM observed
            WHERE principal IS NOT NULL AND btrim(principal) <> ''
            GROUP BY principal
            ORDER BY MAX(seen_at) DESC, principal ASC;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<ObservedPrincipalRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows
            .Select(r => new ObservedPrincipalDto(
                r.Principal,
                r.ObservedSources,
                r.ObservedRoleEvidence,
                r.ActivityCount,
                r.LastSeenAtUtc))
            .ToArray();
    }
}
