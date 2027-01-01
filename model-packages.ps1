param(
    [ValidateSet("small", "medium", "server", "all")]
    [string]$Tier = "all",
    [string]$Proxy = "",
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$root = $PSScriptRoot
$modelsDir = Join-Path $root "models\ocr"
$publishRoot = if ([string]::IsNullOrWhiteSpace($Output)) { Join-Path $root "publish" } else { $Output }
$cacheDir = Join-Path $env:TEMP "iOCR\model-packages\source-cache"
New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null

$clsFile = "ch_ppocr_mobile_v2.0_cls_mobile.onnx"
$clsHash = "e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c"

function Assert-Sha256 {
    param([string]$Path, [string]$Expected, [string]$Label)
    if (-not (Test-Path $Path -PathType Leaf)) {
        throw "Missing file: $Path"
    }
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $Expected.ToLowerInvariant()) {
        throw "SHA256 mismatch for $Label (expected $Expected, got $actual)."
    }
}

function Get-OfficialModel {
    param([string]$Url, [string]$FileName, [string]$Expected, [string]$ProxyAddress)
    $target = Join-Path $cacheDir $FileName
    if (Test-Path $target -PathType Leaf) {
        try {
            Assert-Sha256 -Path $target -Expected $Expected -Label $FileName
            return $target
        } catch {
            Remove-Item $target -Force
        }
    }
    Write-Host "Downloading official model $FileName..." -ForegroundColor Cyan
    $invokeParams = @{
        Uri = $Url
        OutFile = $target
        UseBasicParsing = $true
    }
    if (-not [string]::IsNullOrWhiteSpace($ProxyAddress)) {
        $invokeParams["Proxy"] = $ProxyAddress
    }
    Invoke-WebRequest @invokeParams
    Assert-Sha256 -Path $target -Expected $Expected -Label $FileName
    return $target
}

function New-ModelZip {
    param([string]$ModelTier, [string[]]$FilePaths)
    $zipName = "iOCR-models-$ModelTier.zip"
    $zipPath = Join-Path $publishRoot $zipName
    if (Test-Path $zipPath) {
        Remove-Item $zipPath -Force
    }
    Compress-Archive -Path $FilePaths -DestinationPath $zipPath -CompressionLevel Optimal

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName -replace "\\", "/" })
    } finally {
        $archive.Dispose()
    }
    foreach ($file in $FilePaths) {
        $name = Split-Path $file -Leaf
        if ($entries -notcontains $name) {
            throw "Model archive $zipName is missing entry: $name"
        }
    }
    $zip = Get-Item $zipPath
    $sha256 = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash
    Write-Host ("Created {0}: {1:N1} MB, SHA256 {2}" -f $zipName, ($zip.Length / 1MB), $sha256) -ForegroundColor Green
}

$smallFiles = @(
    "PP-OCRv6_det_small.onnx",
    "PP-OCRv6_rec_small.onnx",
    "ppocrv6_dict.txt",
    $clsFile
)
$mediumFiles = @(
    "PP-OCRv6_det_medium.onnx",
    "PP-OCRv6_rec_medium.onnx",
    "ppocrv6_dict.txt",
    $clsFile
)
$serverFiles = @(
    "ch_PP-OCRv5_det_server.onnx",
    "ch_PP-OCRv5_rec_server.onnx",
    "ppocrv5_dict.txt",
    $clsFile
)

$smallHashes = @{
    "PP-OCRv6_det_small.onnx" = "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f"
    "PP-OCRv6_rec_small.onnx" = "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884"
    "ppocrv6_dict.txt" = "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d"
    $clsFile = $clsHash
}
$mediumHashes = @{
    "ppocrv6_dict.txt" = "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d"
    $clsFile = $clsHash
}
$serverHashes = @{
    "ppocrv5_dict.txt" = "d1979e9f794c464c0d2e0b70a7fe14dd978e9dc644c0e71f14158cdf8342af1b"
    $clsFile = $clsHash
}

if ($Tier -eq "small" -or $Tier -eq "all") {
    $paths = @()
    foreach ($name in $smallFiles) {
        $path = Join-Path $modelsDir $name
        Assert-Sha256 -Path $path -Expected $smallHashes[$name] -Label $name
        $paths += $path
    }
    New-ModelZip -ModelTier "small" -FilePaths $paths
}

if ($Tier -eq "medium" -or $Tier -eq "all") {
    $scope = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6"
    $paths = @()
    foreach ($name in $mediumFiles) {
        if ($name -eq "PP-OCRv6_det_medium.onnx" -or $name -eq "PP-OCRv6_rec_medium.onnx") {
            $subdir = if ($name -like "*_det_*") { "det" } else { "rec" }
            $expected = if ($name -eq "PP-OCRv6_det_medium.onnx") {
                "92078b7355007ccfffcd4c8cd441a3afd4538904d06881b29a155e1e679907c2"
            } else {
                "eef444829dbbe18d7fea59a3f6eb75647518d2b3a9568d27c92e42940204894b"
            }
            $paths += Get-OfficialModel -Url "$scope/$subdir/$name" -FileName $name -Expected $expected -ProxyAddress $Proxy
        } else {
            $path = Join-Path $modelsDir $name
            Assert-Sha256 -Path $path -Expected $mediumHashes[$name] -Label $name
            $paths += $path
        }
    }
    New-ModelZip -ModelTier "medium" -FilePaths $paths
}

if ($Tier -eq "server" -or $Tier -eq "all") {
    $scope = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5"
    $paths = @()
    foreach ($name in $serverFiles) {
        if ($name -eq "ch_PP-OCRv5_det_server.onnx" -or $name -eq "ch_PP-OCRv5_rec_server.onnx") {
            $subdir = if ($name -like "*_det_*") { "det" } else { "rec" }
            $expected = if ($name -eq "ch_PP-OCRv5_det_server.onnx") {
                "0f8846b1d4bba223a2a2f9d9b44022fbc22cc019051a602b41a7fda9667e4cad"
            } else {
                "e09385400eaaaef34ceff54aeb7c4f0f1fe014c27fa8b9905d4709b65746562a"
            }
            $paths += Get-OfficialModel -Url "$scope/$subdir/$name" -FileName $name -Expected $expected -ProxyAddress $Proxy
        } else {
            $path = Join-Path $modelsDir $name
            Assert-Sha256 -Path $path -Expected $serverHashes[$name] -Label $name
            $paths += $path
        }
    }
    New-ModelZip -ModelTier "server" -FilePaths $paths
}
