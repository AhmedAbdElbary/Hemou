$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$PromImage = "prom/prometheus:v3.2.1@sha256:6927e0919a144aa7616fd0137d4816816d42f6b816de3af269ab065250859a62"
$AmImage = "prom/alertmanager:v0.28.1@sha256:27c475db5fb156cab31d5c18a4251ac7ed567746a2483ff264516437a39b15ba"

Write-Host "Checking Prometheus config and rules..."
docker run --rm `
  -v "${RepoRoot}\docker\observability\prometheus.yml:/etc/prometheus/prometheus.yml:ro" `
  -v "${RepoRoot}\docker\observability\rules:/etc/prometheus/rules:ro" `
  --entrypoint promtool $PromImage `
  check config /etc/prometheus/prometheus.yml
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Running Prometheus alert rule unit tests..."
docker run --rm `
  -v "${RepoRoot}\docker\observability\rules:/etc/prometheus/rules:ro" `
  --entrypoint promtool $PromImage `
  test rules /etc/prometheus/rules/tests/hemou-alerts.test.yml
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Checking Alertmanager config..."
docker run --rm `
  -v "${RepoRoot}\docker\observability\alertmanager.yml:/etc/alertmanager/alertmanager.yml:ro" `
  --entrypoint amtool $AmImage `
  check-config /etc/alertmanager/alertmanager.yml
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "All Prometheus and Alertmanager checks passed."
