param(
    [string]$TargetDir = ".data/models/reranker",
    [string]$Revision = "c5ee24cb16019beea0893ab7796b16966081762a",
    [switch]$VerifyOnly
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

# Quantized cross-encoder/ms-marco-MiniLM-L6-v2 (Apache-2.0) pinned to immutable Hugging Face commit
$files = @(
    @{ Remote = "onnx/model_quantized.onnx"; Local = "model.onnx" },
    @{ Remote = "tokenizer.json"; Local = "tokenizer.json" },
    @{ Remote = "config.json"; Local = "config.json" }
)

$manifestPath = Join-Path $TargetDir "manifest.sha256"

if (-not $VerifyOnly) {
    $baseUrl = "https://huggingface.co/Xenova/ms-marco-MiniLM-L-6-v2/resolve/$Revision"
    $manifestLines = @()
    foreach ($f in $files) {
        $dest = Join-Path $TargetDir $f.Local
        $url = "$baseUrl/$($f.Remote)"
        Write-Host "Downloading $url -> $dest"
        Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
        $hash = (Get-FileHash -Path $dest -Algorithm SHA256).Hash.ToLowerInvariant()
        Write-Host "  SHA-256 ($($f.Local)): $hash"
        $manifestLines += "$hash  $($f.Local)"
    }
    Set-Content -Path $manifestPath -Value $manifestLines -Encoding UTF8
    Write-Host "Wrote checksum manifest to $manifestPath"
}
else {
    if (-not (Test-Path $manifestPath)) {
        throw "Offline verify failed: checksum manifest '$manifestPath' not found."
    }
    $expected = @{}
    foreach ($line in Get-Content $manifestPath) {
        if ($line -match '^([0-9a-fA-F]{64})\s+(.+)$') {
            $expected[$matches[2].Trim()] = $matches[1].ToLowerInvariant()
        }
    }
    foreach ($f in $files) {
        $dest = Join-Path $TargetDir $f.Local
        if (-not (Test-Path $dest)) {
            throw "Offline verify failed: missing '$dest'."
        }
        $actual = (Get-FileHash -Path $dest -Algorithm SHA256).Hash.ToLowerInvariant()
        if (-not $expected.ContainsKey($f.Local) -or $actual -ne $expected[$f.Local]) {
            throw "SHA-256 mismatch for '$($f.Local)': expected '$($expected[$f.Local])', actual '$actual'."
        }
        Write-Host "Verified $($f.Local): $actual"
    }
}

Write-Host "Mount $TargetDir read-only at /models/reranker and set Expected*Sha256 in configuration."
