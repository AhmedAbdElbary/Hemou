# Observability Runbook

## 1. Starting the Observability Stack
```bash
# Local
docker compose -f docker-compose.yml -f docker-compose.local.yml --profile observability up -d

# Production (internal-only ports; no public exposure)
docker compose -f docker-compose.yml -f docker-compose.prod.yml --profile observability up -d
```

## 2. Accessing Dashboards in Production (SSH Tunnel)
In production, Prometheus (`9090`), Alertmanager (`9093`), Pushgateway (`9091`), and Aspire Dashboard (`18888`) are NOT published to the host's public interface. Access them over an SSH tunnel:
```bash
ssh -N -L 18888:127.0.0.1:18888 -L 9090:127.0.0.1:9090 -L 9093:127.0.0.1:9093 ops@<vm-host>
```
Then open `http://localhost:18888` and sign in with `HEMOU_ASPIRE_BROWSER_TOKEN`.

## 3. Verifying Alert Rules
```bash
./scripts/ops/test-alert-rules.sh
```
See `docs/observability/metrics-and-alerts.md` for SLO definitions and alert response actions.
