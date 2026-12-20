# Deployment Runbook

## 1. Preconditions
- Target VM has Docker Engine + Compose v2 installed.
- `.env` is populated from `.env.example` (`chmod 600 .env`) with real credentials, `HEMOU_PROD_DB_CONNECTION_STRING` (`SSL Mode=VerifyFull`), `HEMOU_PROD_AUTH_AUTHORITY` (HTTPS), and `HEMOU_PUBLIC_HOSTNAME`.
- Managed PostgreSQL 17+ has `pgvector` enabled and PITR active.
- Note: `Hemou.ParseWorker` runs as an isolated subprocess inside `hemou-api` (not a separate Compose service).

## 2. Production Deploy
1. Run pre-migration backup gate before enabling migrations:
   ```bash
   HEMOU_DEPLOYMENT_MODE=Production ./scripts/ops/pre-migration-backup.sh
   ```
2. Pull digest-pinned images and start stack:
   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml pull
   docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d
   ```
3. Verify health via Caddy:
   ```bash
   curl -fsS "https://${HEMOU_PUBLIC_HOSTNAME}/api/health"
   ```

## 3. Local Offline Deploy
```bash
docker compose -f docker-compose.yml -f docker-compose.local.yml up -d
```
