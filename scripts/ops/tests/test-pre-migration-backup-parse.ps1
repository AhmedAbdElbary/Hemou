$ErrorActionPreference = "Stop"

# Smoke test for pre-migration-backup.ps1 connection-string parsing. Needs no database.

$Script = Join-Path (Split-Path -Parent $PSScriptRoot) "pre-migration-backup.ps1"
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { throw "Parse errors in ${Script}: $errors" }
$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq "ConvertFrom-HemouPgConnectionString" }, $true)
. ([scriptblock]::Create($fn.Extent.Text))

$failures = 0
function Test-Case([string]$Name, [string]$ConnectionString, [hashtable]$Expected) {
  $pg = ConvertFrom-HemouPgConnectionString $ConnectionString 3>$null
  foreach ($k in "PGHOST", "PGPORT", "PGDATABASE", "PGUSER", "PGPASSWORD", "PGSSLMODE") {
    $exp = if ($Expected.ContainsKey($k)) { $Expected[$k] } else { "" }
    if ($pg[$k] -cne $exp) {
      Write-Host "FAIL [$Name] ${k}: expected '$exp', got '$($pg[$k])'"
      $script:failures++
    }
  }
  Write-Host "ok [$Name]"
}

Test-Case "uri" "postgresql://hemou_app:p%40ss%3Bword@db.example.com:6543/hemou?sslmode=verify-full&application_name=x" @{
  PGHOST = "db.example.com"; PGPORT = "6543"; PGDATABASE = "hemou"; PGUSER = "hemou_app"; PGPASSWORD = "p@ss;word"; PGSSLMODE = "verify-full" }
Test-Case "uri-minimal" "postgres://db/hemou" @{ PGHOST = "db"; PGDATABASE = "hemou" }
Test-Case "npgsql" "Host=db;Port=5432;Database=hemou;Username=hemou_app;Password=p@ss;word;SSL Mode=Require" @{
  PGHOST = "db"; PGPORT = "5432"; PGDATABASE = "hemou"; PGUSER = "hemou_app"; PGPASSWORD = "p@ss;word"; PGSSLMODE = "require" }
Test-Case "npgsql-aliases" "server = db2 ; initial catalog=hemou;User ID=svc;PWD=secret;sslmode=VerifyFull;Pooling=true" @{
  PGHOST = "db2"; PGDATABASE = "hemou"; PGUSER = "svc"; PGPASSWORD = "secret"; PGSSLMODE = "verify-full" }
Test-Case "npgsql-quoted" 'Host=db;Database="he;mou";User Id=app;Password="a;b=""c""";SslMode=VerifyCA' @{
  PGHOST = "db"; PGDATABASE = "he;mou"; PGUSER = "app"; PGPASSWORD = 'a;b="c"'; PGSSLMODE = "verify-ca" }

$saved = $env:HEMOU_PROD_DB_CONNECTION_STRING
try {
  $env:HEMOU_PROD_DB_CONNECTION_STRING = "Host=db;Username=u;Password=topsecret;SSL Mode=Disable"
  $output = (& $Script -ParseOnly) -join "`n"
  $expectedOutput = "PGHOST=db`nPGPORT=`nPGDATABASE=`nPGUSER=u`nPGPASSWORD=<redacted>`nPGSSLMODE=disable"
  if ($output -cne $expectedOutput -or $output -match "topsecret") {
    Write-Host "FAIL [parse-only] unexpected output:`n$output"
    $failures++
  }
  Write-Host "ok [parse-only]"

  $env:HEMOU_PROD_DB_CONNECTION_STRING = "Host=db;SSL Mode=Bogus"
  $threw = $false
  try { & $Script -ParseOnly | Out-Null } catch { $threw = $true }
  if (-not $threw) { Write-Host "FAIL [invalid-sslmode] expected an error"; $failures++ }
  Write-Host "ok [invalid-sslmode]"
} finally {
  $env:HEMOU_PROD_DB_CONNECTION_STRING = $saved
}

if ($failures -gt 0) { throw "$failures assertion(s) failed" }
Write-Host "All pre-migration-backup parse tests passed."
