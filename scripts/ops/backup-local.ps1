$ErrorActionPreference = "Stop"

$BackupRoot = if ($env:HEMOU_BACKUP_TARGET) { $env:HEMOU_BACKUP_TARGET } else { ".\.data\backups" }
$RetentionDays = if ($env:HEMOU_BACKUP_RETENTION_DAYS) { [int]$env:HEMOU_BACKUP_RETENTION_DAYS } else { 14 }
$PgContainer = if ($env:HEMOU_PG_CONTAINER) { $env:HEMOU_PG_CONTAINER } else { "hemou-pg" }
$PgDb = if ($env:HEMOU_PG_DB) { $env:HEMOU_PG_DB } else { "hemou" }
$PgUser = if ($env:HEMOU_PG_USER) { $env:HEMOU_PG_USER } else { "hemou" }
$PushgatewayUrl = if ($env:HEMOU_PUSHGATEWAY_URL) { $env:HEMOU_PUSHGATEWAY_URL } else { "http://127.0.0.1:9091" }
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

# Compose prefixes named volumes with the project name (COMPOSE_PROJECT_NAME from the environment
# or .env, else the normalized repository directory name). HEMOU_BLOB_VOLUME overrides the full name.
if ($env:HEMOU_BLOB_VOLUME) {
  $BlobVolume = $env:HEMOU_BLOB_VOLUME
} else {
  $ProjectName = $env:COMPOSE_PROJECT_NAME
  $EnvFile = Join-Path $RepoRoot ".env"
  if (-not $ProjectName -and (Test-Path $EnvFile)) {
    $line = Get-Content $EnvFile | Where-Object { $_ -match '^\s*COMPOSE_PROJECT_NAME\s*=' } | Select-Object -Last 1
    if ($line) { $ProjectName = ($line -split "=", 2)[1].Trim().Trim('"', "'") }
  }
  if (-not $ProjectName) { $ProjectName = Split-Path -Leaf $RepoRoot }
  $ProjectName = ($ProjectName.ToLowerInvariant() -replace '[^a-z0-9_-]', '') -replace '^[^a-z0-9]+', ''
  $BlobVolume = "${ProjectName}_hemou_blob_data"
}

$Ts = (Get-Date).ToUniversalTime().ToString("yyyyMMddTHHmmssZ")
$DestDir = Join-Path $BackupRoot $Ts

function Push-BackupMetric([int]$Status) {
  $epoch = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
  $body = "# TYPE hemou_backup_last_status gauge`nhemou_backup_last_status $Status`n"
  if ($Status -eq 1) {
    $body += "# TYPE hemou_backup_last_success_timestamp_seconds gauge`nhemou_backup_last_success_timestamp_seconds $epoch`n"
  }
  try {
    Invoke-RestMethod -Uri "$PushgatewayUrl/metrics/job/hemou_backup" -Method Post -Body $body -TimeoutSec 5 | Out-Null
  } catch { }
}

try {
  $ErrorActionPreference = "Continue"
  docker volume inspect $BlobVolume 2>&1 | Out-Null
  $volumeExit = $LASTEXITCODE
  $ErrorActionPreference = "Stop"
  if ($volumeExit -ne 0) {
    throw "[backup-local] Blob volume '$BlobVolume' does not exist. Set COMPOSE_PROJECT_NAME or HEMOU_BLOB_VOLUME (see 'docker volume ls')."
  }
  New-Item -ItemType Directory -Force -Path $DestDir | Out-Null
  $DestAbs = (Resolve-Path $DestDir).Path

  Write-Host "[backup-local] Dumping PostgreSQL database '$PgDb' from '$PgContainer'..."
  $dumpPath = Join-Path $DestAbs "hemou.pg.dump"
  # Dump inside the container and docker cp it out: binary pg_dump output must never cross a
  # PowerShell pipeline (not byte-safe, and Set-Content -AsByteStream is PowerShell 7-only).
  $containerDump = "/tmp/hemou-backup-$Ts.pg.dump"
  docker exec $PgContainer pg_dump -U $PgUser -d $PgDb -Fc -f $containerDump
  if ($LASTEXITCODE -ne 0) { throw "pg_dump failed" }
  docker cp "${PgContainer}:$containerDump" $dumpPath
  $copyExit = $LASTEXITCODE
  docker exec $PgContainer rm -f $containerDump | Out-Null
  if ($copyExit -ne 0) { throw "copying pg_dump output from container failed" }

  Write-Host "[backup-local] Archiving blob volume '$BlobVolume' and writing blobs.manifest..."
  docker run --rm -v "${BlobVolume}:/blobs:ro" -v "${DestAbs}:/out" alpine:3.21 sh -c 'set -e; tar -czf /out/blobs.tar.gz -C /blobs .; cd /blobs; find . -type f -exec sha256sum {} + | sed ''s|  \./|  |'' > /out/blobs.manifest'
  if ($LASTEXITCODE -ne 0) { throw "blob archive failed" }

  Write-Host "[backup-local] Writing SHA-256 manifest..."
  $dumpHash = (Get-FileHash -Path $dumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
  $blobHash = (Get-FileHash -Path (Join-Path $DestAbs "blobs.tar.gz") -Algorithm SHA256).Hash.ToLowerInvariant()
  $blobManifestHash = (Get-FileHash -Path (Join-Path $DestAbs "blobs.manifest") -Algorithm SHA256).Hash.ToLowerInvariant()
  @(
    "$dumpHash  hemou.pg.dump",
    "$blobHash  blobs.tar.gz",
    "$blobManifestHash  blobs.manifest"
  ) | Set-Content -Path (Join-Path $DestAbs "manifest.sha256") -Encoding Ascii

  Write-Host "[backup-local] Pruning backups older than $RetentionDays days..."
  $cutoff = (Get-Date).AddDays(-$RetentionDays)
  Get-ChildItem -Path $BackupRoot -Directory | Where-Object { $_.LastWriteTime -lt $cutoff } | Remove-Item -Recurse -Force

  Push-BackupMetric 1
  Write-Host "[backup-local] Completed: $DestAbs"
} catch {
  Push-BackupMetric 0
  throw
}
