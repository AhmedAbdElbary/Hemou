# Runs a pre-migration database backup and writes the JSON marker expected by
# Hemou:Database:PreMigrationBackupMarkerPath.
#
# Production mode reads HEMOU_PROD_DB_CONNECTION_STRING as either a postgres:// / postgresql://
# URI or an Npgsql key/value string (Host=...;Port=...;Database=...;Username=...;Password=...;SSL Mode=...)
# and passes it to pg_dump as PGHOST/PGPORT/PGDATABASE/PGUSER/PGPASSWORD/PGSSLMODE.
# -ParseOnly prints the resolved PG* variables (password redacted) without running pg_dump.
param([switch]$ParseOnly)

$ErrorActionPreference = "Stop"

function ConvertFrom-HemouPgConnectionString([string]$ConnectionString) {
  $pg = [ordered]@{ PGHOST = ""; PGPORT = ""; PGDATABASE = ""; PGUSER = ""; PGPASSWORD = ""; PGSSLMODE = "" }

  $setSslMode = {
    param([string]$Value)
    switch ($Value.ToLowerInvariant().Replace("-", "")) {
      "disable" { return "disable" }
      "allow" { return "allow" }
      "prefer" { return "prefer" }
      "require" { return "require" }
      "verifyca" { return "verify-ca" }
      "verifyfull" { return "verify-full" }
      default { throw "[pre-migration-backup] Unsupported SSL mode '$Value'" }
    }
  }

  $assign = {
    param([string]$Key, [string]$Value)
    switch ($Key.ToLowerInvariant().Replace(" ", "").Replace("_", "")) {
      { $_ -in "host", "server" } { $pg.PGHOST = $Value; break }
      "port" { $pg.PGPORT = $Value; break }
      { $_ -in "database", "initialcatalog", "db" } { $pg.PGDATABASE = $Value; break }
      { $_ -in "username", "userid", "user", "uid" } { $pg.PGUSER = $Value; break }
      { $_ -in "password", "pwd", "psw" } { $pg.PGPASSWORD = $Value; break }
      "sslmode" { $pg.PGSSLMODE = & $setSslMode $Value; break }
      default { Write-Warning "[pre-migration-backup] Ignoring unsupported connection string key '$Key'" }
    }
  }

  if ($ConnectionString -match '^postgres(ql)?://') {
    $rest = $ConnectionString.Substring($ConnectionString.IndexOf("://") + 3)
    $query = ""
    $q = $rest.IndexOf("?")
    if ($q -ge 0) { $query = $rest.Substring($q + 1); $rest = $rest.Substring(0, $q) }
    $slash = $rest.IndexOf("/")
    $authority = if ($slash -ge 0) { $rest.Substring(0, $slash) } else { $rest }
    $path = if ($slash -ge 0) { $rest.Substring($slash + 1) } else { "" }
    $hostPort = $authority
    $at = $authority.LastIndexOf("@")
    if ($at -ge 0) {
      $userInfo = $authority.Substring(0, $at)
      $hostPort = $authority.Substring($at + 1)
      $colon = $userInfo.IndexOf(":")
      if ($colon -ge 0) {
        $pg.PGUSER = [Uri]::UnescapeDataString($userInfo.Substring(0, $colon))
        $pg.PGPASSWORD = [Uri]::UnescapeDataString($userInfo.Substring($colon + 1))
      } else {
        $pg.PGUSER = [Uri]::UnescapeDataString($userInfo)
      }
    }
    if ($hostPort.StartsWith("[")) {
      $close = $hostPort.IndexOf("]")
      $pg.PGHOST = $hostPort.Substring(1, $close - 1)
      $after = $hostPort.Substring($close + 1)
      if ($after.StartsWith(":")) { $pg.PGPORT = $after.Substring(1) }
    } else {
      $colon = $hostPort.IndexOf(":")
      if ($colon -ge 0) { $pg.PGHOST = $hostPort.Substring(0, $colon); $pg.PGPORT = $hostPort.Substring($colon + 1) } else { $pg.PGHOST = $hostPort }
    }
    $pg.PGHOST = [Uri]::UnescapeDataString($pg.PGHOST)
    if ($path) { $pg.PGDATABASE = [Uri]::UnescapeDataString($path) }
    foreach ($pair in ($query -split "&")) {
      $eq = $pair.IndexOf("=")
      if ($eq -ge 0 -and $pair.Substring(0, $eq) -eq "sslmode") {
        $pg.PGSSLMODE = & $setSslMode ([Uri]::UnescapeDataString($pair.Substring($eq + 1)))
      }
    }
  } else {
    $s = $ConnectionString
    $n = $s.Length
    $i = 0
    $lastKey = ""
    $lastValue = ""
    while ($i -lt $n) {
      $keyStart = $i
      while ($i -lt $n -and $s[$i] -ne "=" -and $s[$i] -ne ";") { $i++ }
      $key = $s.Substring($keyStart, $i - $keyStart).Trim()
      if ($i -ge $n -or $s[$i] -eq ";") {
        $i++
        # Lenient: a segment without '=' is treated as part of the previous unquoted value
        # (e.g. Password=p@ss;word). Quote values containing ';' to avoid ambiguity.
        if ($key -and $lastKey) {
          $lastValue += ";$key"
          & $assign $lastKey $lastValue
        }
        continue
      }
      $i++
      while ($i -lt $n -and [char]::IsWhiteSpace($s[$i])) { $i++ }
      $value = New-Object System.Text.StringBuilder
      if ($i -lt $n -and ($s[$i] -eq '"' -or $s[$i] -eq "'")) {
        $quote = $s[$i]
        $i++
        while ($i -lt $n) {
          if ($s[$i] -eq $quote) {
            if ($i + 1 -lt $n -and $s[$i + 1] -eq $quote) { [void]$value.Append($quote); $i += 2; continue }
            $i++
            break
          }
          [void]$value.Append($s[$i])
          $i++
        }
        while ($i -lt $n -and $s[$i] -ne ";") { $i++ }
        $valueText = $value.ToString()
        $lastKey = ""
      } else {
        while ($i -lt $n -and $s[$i] -ne ";") { [void]$value.Append($s[$i]); $i++ }
        $valueText = $value.ToString().TrimEnd()
        $lastKey = $key
      }
      $i++
      $lastValue = $valueText
      & $assign $key $valueText
    }
  }

  if (-not $pg.PGHOST) { throw "[pre-migration-backup] Connection string has no host" }
  return $pg
}

if ($ParseOnly) {
  if (-not $env:HEMOU_PROD_DB_CONNECTION_STRING) { throw "HEMOU_PROD_DB_CONNECTION_STRING is required" }
  $pg = ConvertFrom-HemouPgConnectionString $env:HEMOU_PROD_DB_CONNECTION_STRING
  foreach ($k in $pg.Keys) {
    $shown = if ($k -eq "PGPASSWORD" -and $pg[$k]) { "<redacted>" } else { $pg[$k] }
    Write-Output "$k=$shown"
  }
  return
}

$Mode = if ($env:HEMOU_DEPLOYMENT_MODE) { $env:HEMOU_DEPLOYMENT_MODE } else { "Local" }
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

if ($Mode -eq "Production") {
  if (-not $env:HEMOU_PROD_DB_CONNECTION_STRING) { throw "HEMOU_PROD_DB_CONNECTION_STRING is required in Production mode" }
  $pg = ConvertFrom-HemouPgConnectionString $env:HEMOU_PROD_DB_CONNECTION_STRING
  $savedEnv = @{}
  foreach ($k in $pg.Keys) {
    $savedEnv[$k] = [Environment]::GetEnvironmentVariable($k, "Process")
    $value = if ($pg[$k]) { $pg[$k] } else { $null }
    [Environment]::SetEnvironmentVariable($k, $value, "Process")
  }
  try {
    # pg_dump writes the file itself (-f); binary output never crosses a PowerShell pipeline.
    pg_dump -Fc -f $DumpPath
    if ($LASTEXITCODE -ne 0) { throw "pg_dump failed" }
  } finally {
    foreach ($k in $savedEnv.Keys) { [Environment]::SetEnvironmentVariable($k, $savedEnv[$k], "Process") }
  }
} else {
  # Dump inside the container and docker cp it out: binary pg_dump output must never cross a
  # PowerShell pipeline (not byte-safe, and Set-Content -AsByteStream is PowerShell 7-only).
  $containerDump = "/tmp/hemou-pre-migration-$TsSlug.pg.dump"
  docker exec $PgContainer pg_dump -U $PgUser -d $PgDb -Fc -f $containerDump
  if ($LASTEXITCODE -ne 0) { throw "pg_dump failed" }
  docker cp "${PgContainer}:$containerDump" $DumpPath
  $copyExit = $LASTEXITCODE
  docker exec $PgContainer rm -f $containerDump | Out-Null
  if ($copyExit -ne 0) { throw "copying pg_dump output from container failed" }
}

$Sha256 = (Get-FileHash -Path $DumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
$MarkerObj = @{
  completedAtUtc = $Ts
  sha256 = $Sha256
  target = $DumpPath
} | ConvertTo-Json -Compress
Set-Content -Path $MarkerPath -Value $MarkerObj -Encoding Ascii -NoNewline
Write-Host "[pre-migration-backup] Wrote marker: $MarkerPath"
