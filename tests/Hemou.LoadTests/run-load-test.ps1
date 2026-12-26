param(
  [string]$Plan = "search.jmx",
  [string]$HostName = $(if ($env:HEMOU_LOAD_HOST) { $env:HEMOU_LOAD_HOST } else { "localhost" }),
  [string]$Port = $(if ($env:HEMOU_LOAD_PORT) { $env:HEMOU_LOAD_PORT } else { "8443" }),
  [string]$Protocol = $(if ($env:HEMOU_LOAD_PROTOCOL) { $env:HEMOU_LOAD_PROTOCOL } else { "https" }),
  [int]$Users = $(if ($env:HEMOU_LOAD_USERS) { [int]$env:HEMOU_LOAD_USERS } else { 50 }),
  [int]$RampSeconds = $(if ($env:HEMOU_LOAD_RAMP_SECONDS) { [int]$env:HEMOU_LOAD_RAMP_SECONDS } else { 30 }),
  [int]$DurationSeconds = $(if ($env:HEMOU_LOAD_DURATION_SECONDS) { [int]$env:HEMOU_LOAD_DURATION_SECONDS } else { 120 }),
  [string]$BearerToken = $(if ($env:HEMOU_LOAD_BEARER_TOKEN) { $env:HEMOU_LOAD_BEARER_TOKEN } else { "" }),
  [string]$DockerNetwork = $(if ($env:HEMOU_LOAD_DOCKER_NETWORK) { $env:HEMOU_LOAD_DOCKER_NETWORK } else { "" })
)
$ErrorActionPreference = "Stop"

$Ts = (Get-Date).ToUniversalTime().ToString("yyyyMMddTHHmmssZ")
$PlanBase = [System.IO.Path]::GetFileNameWithoutExtension($Plan)
$OutDir = Join-Path $PSScriptRoot "out\$PlanBase-$Ts"
New-Item -ItemType Directory -Force -Path (Join-Path $OutDir "report") | Out-Null

docker build -t hemou/jmeter:5.6.3 $PSScriptRoot
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$NetworkArgs = @()
if ($DockerNetwork) { $NetworkArgs = @("--network", $DockerNetwork) }

docker run --rm @NetworkArgs `
  -v "${PSScriptRoot}:/tests:ro" `
  -v "${OutDir}:/out" `
  hemou/jmeter:5.6.3 `
  -n -t "/tests/$Plan" `
  "-Jhost=$HostName" `
  "-Jport=$Port" `
  "-Jprotocol=$Protocol" `
  "-Jusers=$Users" `
  "-JrampSeconds=$RampSeconds" `
  "-JdurationSeconds=$DurationSeconds" `
  "-JbearerToken=$BearerToken" `
  "-Jjmeter.reportgenerator.temp_dir=/out/tmp" `
  -l /out/results.jtl `
  -e -o /out/report
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Load test report written to: $OutDir\report\index.html"
