$ErrorActionPreference = "Stop"

$MarkerPath = if ($env:HEMOU_BACKUP_MARKER_PATH) { $env:HEMOU_BACKUP_MARKER_PATH } else { ".\.data\backup-markers\pre-migration-backup.json" }
$BackupRoot = if ($env:HEMOU_BACKUP_TARGET) { $env:HEMOU_BACKUP_TARGET } else { ".\.data\backups" }
$PgContainer = if ($env:HEMOU_PG_CONTAINER) { $env:HEMOU_PG_CONTAINER } else { "hemou-pg" }
$PgDb = if ($env:HEMOU_PG_DB) { $env:HEMOU_PG_DB } else { "hemou" }
$PgUser = if ($env:HEMOU_PG_USER) { $env:HEMOU_PG_USER } else { "hemou" }

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $MarkerPath) | Out-Null
New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null

$Ts = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$TsSlug = (Get-Date).ToUniversalTime().ToString("yyyyMMddTHHmmssZ")
$DumpPath = Join-Path (Resolve-Path $BackupRoot).Path "pre-migration-$TsSlug.pg.dump"

docker exec $PgContainer pg_dump -U $PgUser -d $PgDb -Fc | Set-Content -Path $DumpPath -AsByteStream
if ($LASTEXITCODE -ne 0) { throw "pg_dump failed" }

$Sha256 = (Get-FileHash -Path $DumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
$MarkerObj = @{
  completedAtUtc = $Ts
  sha256 = $Sha256
  target = $DumpPath
} | ConvertTo-Json -Compress
Set-Content -Path $MarkerPath -Value $MarkerObj -Encoding Ascii -NoNewline
Write-Host "[pre-migration-backup] Wrote marker: $MarkerPath"
