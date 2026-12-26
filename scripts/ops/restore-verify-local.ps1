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

Write-Host "[restore-verify] Extracting blobs.tar.gz and verifying contents..."
$BlobTmp = Join-Path (Resolve-Path $BackupRoot).Path ".restore-verify-blobs-$([guid]::NewGuid().ToString('N').Substring(0,8))"
New-Item -ItemType Directory -Force -Path $BlobTmp | Out-Null
try {
  $blobArchive = Join-Path $LatestDir.FullName "blobs.tar.gz"
  # Prefer Windows bsdtar: GNU tar (e.g. from Git) treats "D:\..." as a remote host path.
  $tar = Join-Path $env:SystemRoot "System32\tar.exe"
  if (-not (Test-Path $tar)) { $tar = "tar" }
  & $tar -xzf $blobArchive -C $BlobTmp
  if ($LASTEXITCODE -ne 0) { throw "Extracting blobs.tar.gz failed" }
  $blobCount = @(Get-ChildItem -Path $BlobTmp -Recurse -File -Force).Count
  $blobManifestPath = Join-Path $LatestDir.FullName "blobs.manifest"
  if (Test-Path $blobManifestPath) {
    $blobLines = @(Get-Content $blobManifestPath | Where-Object { $_ })
    $expectedBlobCount = $blobLines.Count
    foreach ($line in $blobLines) {
      if ($line -notmatch "^([0-9a-fA-F]{64})\s+(.+)$") { throw "Malformed blobs.manifest line: $line" }
      $expected = $Matches[1].ToLowerInvariant()
      $blobFile = Join-Path $BlobTmp $Matches[2]
      if (-not (Test-Path -LiteralPath $blobFile -PathType Leaf)) { throw "Blob missing after extraction: $($Matches[2])" }
      $actual = (Get-FileHash -LiteralPath $blobFile -Algorithm SHA256).Hash.ToLowerInvariant()
      if ($actual -ne $expected) { throw "Blob checksum mismatch for $($Matches[2])" }
    }
  } else {
    Write-Warning "[restore-verify] No blobs.manifest (older backup); checking file count against archive listing only."
    $expectedBlobCount = @(& $tar -tzf $blobArchive | Where-Object { $_ -and -not $_.EndsWith("/") }).Count
  }
  if ($blobCount -ne $expectedBlobCount) { throw "Extracted $blobCount blob files, expected $expectedBlobCount" }
  Write-Host "[restore-verify] blobs=$blobCount extracted and verified."
} finally {
  Remove-Item -LiteralPath $BlobTmp -Recurse -Force -ErrorAction SilentlyContinue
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
