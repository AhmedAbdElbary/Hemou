# Rollback Runbook

## 1. Application Container Rollback
DbUp migrations are **forward-only** (do not attempt automated schema down-migrations).

1. Set `HEMOU_IMAGE_TAG` in `.env` to the previous known-good release tag (and restore the prior pinned image digests in `docker-compose.yml` from git tag).
2. Re-deploy containers:
   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --no-deps api web mock-internal-api
   ```
3. Verify `/api/health` returns `200 OK`.

## 2. Database Rollback (Failed Schema Migration)
If a forward-only migration left the schema incompatible with the prior binary:
1. Stop `api`: `docker compose -f docker-compose.yml -f docker-compose.prod.yml stop api`
2. Restore the managed PostgreSQL instance to the pre-migration PITR timestamp (or restore the `pre-migration-*.pg.dump` taken by `scripts/ops/pre-migration-backup.sh`).
3. Verify with `scripts/ops/prod-pitr-verify.sh` and restart `api` on the previous image tag.
