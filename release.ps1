param(
    [ValidateSet("win-x64", "win-x86")]
    [string]$Runtime = "win-x64",
    [string]$Configuration = "Release",
    [string]$Version = "",
    [string]$Proxy = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$csproj = Join-Path $root "iOCR.csproj"
$buildScript = Join-Path $root "build.ps1"
$modelPackagesScript = Join-Path $root "model-packages.ps1"

if (-not (Test-Path $buildScript -PathType Leaf)) {
    throw "Build script not found: $buildScript"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $csprojText = Get-Content $csproj -Raw
    if ($csprojText -notmatch "<Version>\s*([^<\s]+)\s*</Version>") {
        throw "Unable to read <Version> from $csproj"
    }
    $Version = $Matches[1]
}

$publishRoot = Join-Path $root "publish"
$publishDir = Join-Path $publishRoot $Runtime
$zipName = "iOCR-v$Version-$Runtime.zip"
$zipPath = Join-Path $publishRoot $zipName

Write-Host "Publishing iOCR v$Version ($Runtime, $Configuration, mobile models only)..." -ForegroundColor Cyan
& $buildScript -Runtime $Runtime -Configuration $Configuration -Output $publishDir -ModelProfile mobile
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code $LASTEXITCODE."
}

$requiredFiles = @(
    "iOCR.exe",
    "README.md",
    "Microsoft.ML.OnnxRuntime.dll",
    "onnxruntime.dll",
    "DirectML.dll"
)
foreach ($name in $requiredFiles) {
    $file = Join-Path $publishDir $name
    if (-not (Test-Path $file -PathType Leaf)) {
        throw "Published output is missing required file: $file"
    }
}

$modelsDir = Join-Path $publishDir "models"
if (-not (Test-Path $modelsDir -PathType Container)) {
    throw "Published output is missing required folder: $modelsDir"
}
$modelFiles = @(Get-ChildItem $modelsDir -File)
if ($modelFiles.Count -eq 0) {
    throw "Published models folder is empty: $modelsDir"
}
$expectedModels = @(
    "ch_PP-OCRv5_det_mobile.onnx",
    "ch_PP-OCRv5_rec_mobile.onnx",
    "ppocrv5_dict.txt",
    "ch_ppocr_mobile_v2.0_cls_mobile.onnx"
)
foreach ($name in $expectedModels) {
    if (-not (Test-Path (Join-Path $modelsDir $name) -PathType Leaf)) {
        throw "Published output is missing mobile model file: $name"
    }
}
$extraModels = @($modelFiles | Where-Object { $expectedModels -notcontains $_.Name })
if ($extraModels.Count -gt 0) {
    throw "Program package should contain mobile models only, found: $($extraModels.Name -join ', ')"
}

New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Write-Host "Creating $zipName..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entries = @($archive.Entries | ForEach-Object { $_.FullName -replace "\\", "/" })
} finally {
    $archive.Dispose()
}

foreach ($name in $requiredFiles) {
    if ($entries -notcontains $name) {
        throw "Release archive is missing required entry: $name"
    }
}
if (-not ($entries | Where-Object { $_ -like "models/*" })) {
    throw "Release archive is missing models/* entries."
}
$modelEntries = @($entries | Where-Object { $_ -like "models/*" } | ForEach-Object { ($_ -split "/")[-1] })
if (@($modelEntries | Where-Object { $expectedModels -notcontains $_ }).Count -gt 0) {
    throw "Program archive should contain mobile models only."
}

Write-Host ""
Write-Host "Building standalone small/medium/server model packages..." -ForegroundColor Cyan
& $modelPackagesScript -Tier all -Output $publishRoot -Proxy $Proxy
if ($LASTEXITCODE -ne 0) {
    throw "Model package creation failed with exit code $LASTEXITCODE."
}

$zip = Get-Item $zipPath
$sha256 = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash
Write-Host ""
Write-Host "Release archive created:" -ForegroundColor Green
Write-Host ("  File:    {0}" -f $zip.FullName)
Write-Host ("  Size:    {0:N1} MB ({1:N0} bytes)" -f ($zip.Length / 1MB), $zip.Length)
Write-Host ("  Entries: {0}" -f $entries.Count)
Write-Host ("  SHA256:  {0}" -f $sha256)
