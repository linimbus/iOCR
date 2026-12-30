param(
    [ValidateSet("win-x64", "win-x86")]
    [string]$Runtime = "win-x64",
    [string]$Configuration = "Release",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$csproj = Join-Path $root "iOCR.csproj"
$buildScript = Join-Path $root "build.ps1"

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

Write-Host "Publishing iOCR v$Version ($Runtime, $Configuration)..." -ForegroundColor Cyan
& $buildScript -Runtime $Runtime -Configuration $Configuration -Output $publishDir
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

$zip = Get-Item $zipPath
$sha256 = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash
Write-Host ""
Write-Host "Release archive created:" -ForegroundColor Green
Write-Host ("  File:    {0}" -f $zip.FullName)
Write-Host ("  Size:    {0:N1} MB ({1:N0} bytes)" -f ($zip.Length / 1MB), $zip.Length)
Write-Host ("  Entries: {0}" -f $entries.Count)
Write-Host ("  SHA256:  {0}" -f $sha256)
