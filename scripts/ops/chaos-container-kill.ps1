param(
  [string]$TargetContainer = "hemou-api",
  [int]$TimeoutSeconds = 60
)
$ErrorActionPreference = "Stop"

$initialRestarts = [int](docker inspect --format "{{.RestartCount}}" $TargetContainer)
if ($LASTEXITCODE -ne 0) { throw "Failed to inspect $TargetContainer" }
Write-Host "[chaos] Initial RestartCount for ${TargetContainer}: $initialRestarts"

Write-Host "[chaos] Killing $TargetContainer..."
docker kill $TargetContainer | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to kill $TargetContainer" }

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
while ((Get-Date) -lt $deadline) {
  $status = docker inspect --format "{{.State.Health.Status}}" $TargetContainer 2>$null
  $restarts = [int](docker inspect --format "{{.RestartCount}}" $TargetContainer 2>$null)
  if ($status -eq "healthy" -and $restarts -gt $initialRestarts) {
    Write-Host "[chaos] PASSED: $TargetContainer recovered to healthy (RestartCount=$restarts)."
    exit 0
  }
  Start-Sleep -Seconds 2
}

throw "FAILED: $TargetContainer did not recover to healthy within ${TimeoutSeconds}s."
