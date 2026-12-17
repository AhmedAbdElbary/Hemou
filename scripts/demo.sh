#!/usr/bin/env bash
# Prerequisites: .NET 10 SDK, Docker Engine / Docker Desktop, curl, and python3.
set -euo pipefail

if [ ! -f .env ]; then
  cp .env.example .env
  echo "Created .env from .env.example"
fi

if [ ! -d samples/demo-corpus ] || [ -z "$(ls -A samples/demo-corpus 2>/dev/null || true)" ]; then
  echo "Generating synthetic demo corpus..."
  dotnet run --project tools/Hemou.CorpusGenerator -- --CorpusGenerator:OutputPath samples/demo-corpus --CorpusGenerator:Seed 42
fi

echo "Starting Hemou demo stack..."
docker compose -f docker-compose.yml -f docker-compose.local.yml -f docker-compose.demo.yml up -d --build

echo "Waiting for Keycloak and Hemou API..."
for _ in $(seq 1 40); do
  if curl -fsS http://127.0.0.1:8180/realms/hemou/.well-known/openid-configuration >/dev/null 2>&1 && \
     curl -s -o /dev/null http://127.0.0.1:5000/api/health; then
    break
  fi
  sleep 3
done

echo "Pulling Ollama models (idempotent)..."
docker exec hemou-ollama sh -c "ollama pull llama3.2:3b && ollama pull qwen3-embedding:0.6b"

echo "Triggering demo corpus ingestion as demo Admin..."
TOKEN=$(curl -fsS -X POST http://127.0.0.1:8180/realms/hemou/protocol/openid-connect/token \
  -H "Content-Type: application/x-www-form-urlencoded" \
  -d "client_id=hemou-web&grant_type=password&username=admin&password=HemouDemo!2026" | \
  python3 -c "import sys, json; print(json.load(sys.stdin)['access_token'])")

STATUS=$(curl -s -o /dev/null -w "%{http_code}" -X POST http://127.0.0.1:5000/api/ingestion/jobs \
  -H "Authorization: Bearer ${TOKEN}" \
  -H "Content-Type: application/json" \
  -d '{"source":"demo-corpus"}')

if [ "$STATUS" = "202" ]; then
  echo "Demo corpus ingestion job queued."
elif [ "$STATUS" = "409" ]; then
  echo "Demo corpus ingestion job already active (idempotent)."
else
  echo "Unexpected ingestion trigger status: $STATUS" >&2
  exit 1
fi

cat <<'EOF'

Hemou Demo Ready:
  Web UI:            http://localhost:4200
  API:               http://localhost:5000
  Keycloak:          http://localhost:8180 (realm: hemou)
  Mock Internal API: http://localhost:5050

Demo Users (password: HemouDemo!2026):
  reader             (Reader, group: operations)
  engineer           (Engineer, group: engineering)
  doccontrol         (DocumentController, group: engineering)
  approver           (Approver, group: engineering)
  admin              (Admin, group: operations)
  restricted-reader  (Reader, group: restricted-docs)
  engineering-lead   (Engineer + DocumentController + Approver, groups: engineering, restricted-docs)
EOF
