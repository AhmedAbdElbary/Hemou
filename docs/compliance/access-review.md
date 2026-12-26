# Quarterly Access Review Procedure

**Controls:** ISO 27001 `A.5.15`, `A.5.18`, `A.8.2`, `A.8.3` | SOC 2 `CC6.1`, `CC6.2`, `CC6.3`

## Overview

Hemou delegates user authentication and role assignment to the external OIDC Identity Provider (Keycloak `realm_access.roles`, `ADR-0008`) and maintains no local user-password store. The `GET /api/admin/access-review` endpoint exports an honest, point-in-time snapshot of the authorization policies, persisted ACL grants, and observed principals stored inside Hemou.

## Configuration

- `Hemou:Compliance:AccessReviewExportEnabled` (default `true`; returns `404 Not Found` when `false`)
- `Hemou:Compliance:RetentionPolicyVersion` (default `"1.0"`)

## Procedure

1. **Authenticate as `Admin`:** Obtain an OIDC bearer token with the `Admin` role. Non-admin callers receive `403 Forbidden`; unauthenticated requests receive `401 Unauthorized`.
2. **Export the Hemou Access Review Snapshot:**
   - JSON: `GET /api/admin/access-review?format=json` (default)
   - CSV: `GET /api/admin/access-review?format=csv`
3. **Review Report Sections (and Their Sources):**
   - `rolePermissionMatrix`: Static RBAC role-to-policy and endpoint capability mapping from code (`IdentityServiceRegistration` / `HemouAuthorizationPolicies`).
   - `principalAclGrants`: Persisted ACL grants from PostgreSQL (`hemou_meta.admin_sources.allowed_principals`, `knowledge.documents.allowed_principals` + `acl_overridden`, `retrieval.code_repository_acls.allowed_principals`).
   - `observedPrincipals`: Distinct principals observed in `audit.audit_entries`, `workflow.approval_requests`, `workflow.workflow_runs`, `conversation.conversations`, and `knowledge.documents.acl_overridden_by`, with last-seen timestamps and action-inferred role evidence.
4. **Reconcile with OIDC Identity Provider:** Export current user-to-role and group memberships from Keycloak and verify against `observedPrincipals` and `principalAclGrants` (revoking stale users/groups in Keycloak and updating `admin_sources` / document ACLs as needed).
5. **Verify Audit Trail:** Confirm the export itself was recorded in the M6 audit chain (`action_type = 'AccessReviewExported'`) via `GET /api/audit?actionType=AccessReviewExported` and verify chain integrity via `GET /api/audit/verify`.
6. **Archive Evidence:** Store the exported JSON/CSV alongside the Keycloak membership export and reviewer sign-off in the restricted compliance archive.
