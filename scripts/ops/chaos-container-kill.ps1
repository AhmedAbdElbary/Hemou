param(
  [string]$TargetContainer = "hemou-api",
  [int]$TimeoutSeconds = 60
)
$ErrorActionPreference = "Stop"

$initialRestarts = [int](docker inspect --format "{{.RestartCount}}" $TargetContainer)
if ($LASTEXITCODE -ne 0) { throw "Failed to inspect $TargetContainer" }
Write-Host "[chaos] Initial RestartCount for ${TargetContainer}: $initialRestarts"

# Simulate a real crash: SIGKILL the container's init process from the Docker host PID namespace.
# 'docker kill' marks the container as manually stopped, so restart policies would never apply.
$targetPid = docker inspect --format "{{.State.Pid}}" $TargetContainer
Write-Host "[chaos] SIGKILL host PID $targetPid of $TargetContainer..."
docker run --rm --pid=host alpine:3.21 kill -9 $targetPid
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
