$ErrorActionPreference = "Stop"

$BackupRoot = if ($env:HEMOU_BACKUP_TARGET) { $env:HEMOU_BACKUP_TARGET } else { ".\.data\backups" }
$PgImage = "pgvector/pgvector:0.8.0-pg17@sha256:40b404964359299eefdd5f8518facf1886c562848cf4de13b6eaf91cb70c2b87"

$LatestDir = Get-ChildItem -Path $BackupRoot -Directory | Sort-Object Name | Select-Object -Last 1
if (-not $LatestDir) { throw "No backup directories found in $BackupRoot" }

Write-Host "[restore-verify] Verifying checksums in $($LatestDir.FullName)..."
$manifest = Get-Content (Join-Path $LatestDir.FullName "manifest.sha256")
foreach ($line in $manifest) {
  if ($line -match "^([0-9a-fA-F]+)\s+(.+)$") {
    $expected = $Matches[1].ToLowerInvariant()
    $file = Join-Path $LatestDir.FullName $Matches[2].Trim()
    $actual = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $expected) { throw "Checksum mismatch for $file" }
  }
}

$VerifyContainer = "hemou-pg-restore-verify-$([guid]::NewGuid().ToString('N').Substring(0,8))"
try {
  Write-Host "[restore-verify] Starting throwaway pgvector container '$VerifyContainer'..."
  docker run -d --name $VerifyContainer -e POSTGRES_DB=hemou -e POSTGRES_USER=hemou -e POSTGRES_PASSWORD=verify_only $PgImage | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "Failed to start verify container" }

  for ($i = 0; $i -lt 30; $i++) {
    docker exec $VerifyContainer pg_isready -U hemou -d hemou 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Seconds 1
  }

  Write-Host "[restore-verify] Restoring dump..."
  $dumpFile = Join-Path $LatestDir.FullName "hemou.pg.dump"
  docker cp $dumpFile "${VerifyContainer}:/tmp/hemou.pg.dump"
  docker exec $VerifyContainer pg_restore -U hemou -d hemou --clean --if-exists /tmp/hemou.pg.dump
  if ($LASTEXITCODE -ne 0) { throw "pg_restore failed" }

  $schemaCount = [int](docker exec $VerifyContainer psql -U hemou -d hemou -tAc "SELECT count(*) FROM hemou_meta.schemaversions;")
  $docCount = [int](docker exec $VerifyContainer psql -U hemou -d hemou -tAc "SELECT count(*) FROM knowledge.documents;")
  $auditCount = [int](docker exec $VerifyContainer psql -U hemou -d hemou -tAc "SELECT count(*) FROM audit.audit_entries;")

  Write-Host "[restore-verify] schemaversions=$schemaCount, documents=$docCount, audit_entries=$auditCount"
  if ($schemaCount -lt 1) { throw "schemaversions table is empty" }
  Write-Host "[restore-verify] PASSED."
} finally {
  docker rm -f $VerifyContainer 2>&1 | Out-Null
}
