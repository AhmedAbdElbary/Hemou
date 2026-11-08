# Security Model (M1 Baseline)

1. **Deny-by-Default Access Control (`AccessControlList`):**
   - `Document` and `IngestionSourceOptions` require non-empty `AllowedPrincipals`. Empty principal lists are rejected at domain construction, config validation (`ValidateOnStart`), and PostgreSQL `CHECK (cardinality(allowed_principals) > 0)`.
   - Pre-M4 library/detail/download queries filter in SQL using `allowed_principals && @principals` against `Hemou:Ingestion:DevelopmentPrincipals`. An empty caller principal list returns 0 rows and `404 Not Found` on detail/download (never `403`, avoiding existence leaks).
   - Extracted document metadata cannot mutate ACLs (enforced by `Document.UpdateMetadata`).

2. **Development-Only Endpoint Gate:**
   - All `/api/ingestion/*` and `/api/knowledge/documents/*` endpoints are mapped **only** when `Hemou:Ingestion:EnableAdminEndpoints` is `true` AND `ASPNETCORE_ENVIRONMENT` is `Development`.
   - Enabling `EnableAdminEndpoints` outside `Development` fails startup immediately (`InvalidOperationException`). When disabled, those routes return `404 Not Found`.

3. **Safe File Handling & Download Hardening:**
   - `MagicByteContentSniffer` inspects file headers rather than trusting extensions; mismatches are logged as warnings.
   - Denied extensions/MIME types (`.exe`, `.dll`, `.bat`, `.cmd`, `.ps1`, `.sh`, `.msi`, PE/ELF) are stored at L0 as `Unsupported` and never parsed or executed.
   - `LocalFileSystemBlobStore` validates SHA-256 hex format and canonical full paths to prevent path traversal.
   - Downloads stream through `/api/knowledge/documents/{id}/download` with `Content-Disposition: attachment` (sanitized filename, RFC 5987), stored `Content-Type`, and `X-Content-Type-Options: nosniff`. Internal blob paths/hashes are never exposed.

4. **Secrets & Error Redaction:**
   - `ConnectionStrings:Hemou` is never committed to `appsettings*.json`; it is supplied via user-secrets or environment variables (`ValidateOnStart()`).
   - Internal AI endpoint URLs, connection strings, and raw exception messages/stack traces are never returned in HTTP responses, `ProblemDetails`, or `/api/health`.
