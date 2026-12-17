#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PROM_IMAGE="prom/prometheus:v3.2.1@sha256:6927e0919a144aa7616fd0137d4816816d42f6b816de3af269ab065250859a62"
AM_IMAGE="prom/alertmanager:v0.28.1@sha256:27c475db5fb156cab31d5c18a4251ac7ed567746a2483ff264516437a39b15ba"

echo "Checking Prometheus config and rules..."
docker run --rm \
  -v "${REPO_ROOT}/docker/observability/prometheus.yml:/etc/prometheus/prometheus.yml:ro" \
  -v "${REPO_ROOT}/docker/observability/rules:/etc/prometheus/rules:ro" \
  --entrypoint promtool "${PROM_IMAGE}" \
  check config /etc/prometheus/prometheus.yml

echo "Running Prometheus alert rule unit tests..."
docker run --rm \
  -v "${REPO_ROOT}/docker/observability/rules:/etc/prometheus/rules:ro" \
  --entrypoint promtool "${PROM_IMAGE}" \
  test rules /etc/prometheus/rules/tests/hemou-alerts.test.yml

echo "Checking Alertmanager config..."
docker run --rm \
  -v "${REPO_ROOT}/docker/observability/alertmanager.yml:/etc/alertmanager/alertmanager.yml:ro" \
  --entrypoint amtool "${AM_IMAGE}" \
  check-config /etc/alertmanager/alertmanager.yml

echo "All Prometheus and Alertmanager checks passed."
