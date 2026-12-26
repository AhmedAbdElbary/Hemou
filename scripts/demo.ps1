#!/usr/bin/env pwsh
# Prerequisites: .NET 10 SDK and Docker Engine / Docker Desktop.
$ErrorActionPreference = 'Stop'

if (-not (Test-Path '.env')) {
    Copy-Item '.env.example' '.env'
    Write-Host 'Created .env from .env.example'
}

if (-not (Test-Path 'samples/demo-corpus') -or ((Get-ChildItem 'samples/demo-corpus' -Recurse -File | Measure-Object).Count -eq 0)) {
    Write-Host 'Generating synthetic demo corpus...'
    dotnet run --project tools/Hemou.CorpusGenerator -- --CorpusGenerator:OutputPath samples/demo-corpus --CorpusGenerator:Seed 42
}

Write-Host 'Starting Hemou demo stack (Postgres, Ollama, Keycloak, MockInternalApi, Api, Web)...'
docker compose -f docker-compose.yml -f docker-compose.local.yml -f docker-compose.demo.yml up -d --build

Write-Host 'Waiting for Keycloak, MockInternalApi, and Hemou API...'
for ($i = 0; $i -lt 40; $i++) {
    try {
        $kc = Invoke-WebRequest -Uri 'http://127.0.0.1:8180/realms/hemou/.well-known/openid-configuration' -UseBasicParsing -TimeoutSec 3
        $api = Invoke-WebRequest -Uri 'http://127.0.0.1:5000/api/health' -UseBasicParsing -TimeoutSec 3
        if ($kc.StatusCode -eq 200 -and ($api.StatusCode -eq 200 -or $api.StatusCode -eq 503)) { break }
    } catch {}
    Start-Sleep -Seconds 3
}

Write-Host 'Pulling Ollama models (idempotent)...'
docker exec hemou-ollama sh -c "ollama pull llama3.2:3b && ollama pull qwen3-embedding:0.6b"

Write-Host 'Triggering demo corpus ingestion as demo Admin...'
$tokenResp = Invoke-RestMethod -Method Post `
    -Uri 'http://127.0.0.1:8180/realms/hemou/protocol/openid-connect/token' `
    -ContentType 'application/x-www-form-urlencoded' `
    -Body @{
        client_id  = 'hemou-web'
        grant_type = 'password'
        username   = 'admin'
        password   = 'HemouDemo!2026'
    }

try {
    Invoke-RestMethod -Method Post `
        -Uri 'http://127.0.0.1:5000/api/ingestion/jobs' `
        -Headers @{ Authorization = "Bearer $($tokenResp.access_token)" } `
        -ContentType 'application/json' `
        -Body '{"source":"demo-corpus"}' | Out-Null
    Write-Host 'Demo corpus ingestion job queued.'
} catch {
    if ($_.Exception.Response.StatusCode.value__ -eq 409) {
        Write-Host 'Demo corpus ingestion job already active (idempotent).'
    } else {
        throw
    }
}

Write-Host ''
Write-Host 'Hemou Demo Ready:'
Write-Host '  Web UI:            http://localhost:4200'
Write-Host '  API:               http://localhost:5000'
Write-Host '  Keycloak:          http://localhost:8180 (realm: hemou)'
Write-Host '  Mock Internal API: http://localhost:5050'
Write-Host ''
Write-Host 'Demo Users (password: HemouDemo!2026):'
Write-Host '  reader             (Reader, group: operations)'
Write-Host '  engineer           (Engineer, group: engineering)'
Write-Host '  doccontrol         (DocumentController, group: engineering)'
Write-Host '  approver           (Approver, group: engineering)'
Write-Host '  admin              (Admin, group: operations)'
Write-Host '  restricted-reader  (Reader, group: restricted-docs)'
Write-Host '  engineering-lead   (Engineer + DocumentController + Approver, groups: engineering, restricted-docs)'
