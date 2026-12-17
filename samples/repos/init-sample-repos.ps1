param(
    [string]$TargetRoot = ".data\sample-repos"
)

$ErrorActionPreference = "Stop"

$sourceRoot = $PSScriptRoot
$repos = @("order-service", "billing-service", "notification-worker")

New-Item -ItemType Directory -Force -Path $TargetRoot | Out-Null
$resolvedTarget = (Resolve-Path $TargetRoot).Path

foreach ($repo in $repos) {
    $src = Join-Path $sourceRoot $repo
    $dst = Join-Path $resolvedTarget $repo

    if (-not (Test-Path $src)) {
        throw "Sample source directory not found: $src"
    }

    if (-not (Test-Path (Join-Path $dst ".git"))) {
        if (Test-Path $dst) {
            Remove-Item -Recurse -Force $dst
        }
        Copy-Item -Recurse -Force $src $dst

        Push-Location $dst
        try {
            git init -b main | Out-Null
            git config user.name "Hemou Sample"
            git config user.email "sample@hemou.local"
            git add -A
            git commit -m "Initial commit for $repo" | Out-Null
        }
        finally {
            Pop-Location
        }
        Write-Host "Initialized $repo at $dst"
    }
    else {
        Write-Host "Already initialized: $dst"
    }
}
