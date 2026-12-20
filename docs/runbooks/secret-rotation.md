# Secret Rotation Runbook

Hemou loads secrets from `.env` / environment variables and mounted files (`chmod 600`) without requiring an external vault product.

## 1. Database Password (`HEMOU_PROD_DB_CONNECTION_STRING`)
1. Create or update the dual-password/new credential on the managed PostgreSQL service.
2. Update `HEMOU_PROD_DB_CONNECTION_STRING` in `.env` (preserving `SSL Mode=VerifyFull`).
3. Recreate `api`:
   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --no-deps api
   ```
4. Verify `/api/health` and revoke the old database password.

## 2. AI Provider / S3 / Aspire Browser Token
- `HEMOU_AI_API_KEY`, `HEMOU_S3_ACCESS_KEY` / `HEMOU_S3_SECRET_KEY`: update `.env`, then `docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --no-deps api`.
- `HEMOU_ASPIRE_BROWSER_TOKEN`: generate a new 32-byte hex token (`openssl rand -hex 32`), update `.env`, and recreate `aspire-dashboard`:
  ```bash
  docker compose -f docker-compose.yml -f docker-compose.prod.yml --profile observability up -d --no-deps aspire-dashboard
  ```

## 3. OIDC Signing Keys
Handled by the external HTTPS OIDC IdP via JWKS rotation; `Hemou.Api` refreshes JWKS automatically.
