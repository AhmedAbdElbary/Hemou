param(
    [string]$TargetDir = ".data/models/reranker",
    [string]$Revision = "main"
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

# Quantized cross-encoder/ms-marco-MiniLM-L6-v2 (Apache-2.0)
$baseUrl = "https://huggingface.co/Xenova/ms-marco-MiniLM-L-6-v2/resolve/$Revision"
$files = @(
    @{ Remote = "onnx/model_quantized.onnx"; Local = "model.onnx" },
    @{ Remote = "tokenizer.json"; Local = "tokenizer.json" },
    @{ Remote = "config.json"; Local = "config.json" }
)

foreach ($f in $files) {
    $dest = Join-Path $TargetDir $f.Local
    $url = "$baseUrl/$($f.Remote)"
    Write-Host "Downloading $url -> $dest"
    Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
    $hash = (Get-FileHash -Path $dest -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host "  SHA-256 ($($f.Local)): $hash"
}

Write-Host "Done. Mount $TargetDir read-only at /models/reranker and set Expected*Sha256 in configuration."
