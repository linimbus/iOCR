param(
    [string]$Runtime = "win-x64",
    [string]$Configuration = "Release",
    [string]$Output = "",
    [ValidateSet("mobile", "small", "none")]
    [string]$ModelProfile = "mobile"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$platform = switch ($Runtime.ToLowerInvariant()) {
    "win-x64" { "x64" }
    "win-x86" { "x86" }
    default { throw "Unsupported runtime '$Runtime'. Use win-x64 or win-x86." }
}

if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path "publish" $Runtime
}
$outputPath = if ([IO.Path]::IsPathRooted($Output)) { $Output } else { Join-Path $root $Output }
if (Test-Path $outputPath) { Remove-Item $outputPath -Recurse -Force }

dotnet publish .\iOCR.csproj `
    -c $Configuration `
    -r $Runtime `
    --self-contained false `
    -p:Platform=$platform `
    -p:PlatformTarget=$platform `
    -p:OcrModelProfile=$ModelProfile `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outputPath

if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

$readme = Join-Path $root "README.md"
if (Test-Path $readme) {
    Copy-Item $readme (Join-Path $outputPath "README.md") -Force
}

Write-Host "Done. Output folder: $outputPath" -ForegroundColor Green
Get-ChildItem $outputPath | Select-Object Name, Length | Format-Table -AutoSize
