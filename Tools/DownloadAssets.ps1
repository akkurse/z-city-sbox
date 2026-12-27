<#
.SYNOPSIS
    Downloads and extracts Z-City Assets/zcity_pack archives from GitHub Releases.
.PARAMETER Mode
    "compiled" (default) for running a self-hosted dedicated server, or "source" for editing/recompiling assets in s&box Editor.
.PARAMETER Tag
    GitHub Release tag to download (default: "latest").
.PARAMETER Repo
    GitHub repository in owner/name format (default: "akkurse/z-city-sbox").
#>
param(
    [ValidateSet("compiled", "source")]
    [string]$Mode = "compiled",
    [string]$Tag = "latest",
    [string]$Repo = "akkurse/z-city-sbox"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDir = Join-Path $repoRoot "Assets\zcity_pack"
$assetName = if ($Mode -eq "source") { "zcity_pack-source.zip" } else { "zcity_pack-compiled.zip" }
$url = if ($Tag -eq "latest") {
    "https://github.com/$Repo/releases/latest/download/$assetName"
} else {
    "https://github.com/$Repo/releases/download/$Tag/$assetName"
}

$tmpZip = Join-Path ([System.IO.Path]::GetTempPath()) "zcity_$assetName"

Write-Host "[Z-City] Downloading $assetName ($Mode) from:"
Write-Host "  $url"
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

if (Get-Command curl.exe -ErrorAction SilentlyContinue) {
    & curl.exe -L --fail --retry 3 -o $tmpZip $url
    if ($LASTEXITCODE -ne 0) {
        throw "Download failed (curl exit code $LASTEXITCODE)."
    }
} else {
    Invoke-WebRequest -Uri $url -OutFile $tmpZip -UseBasicParsing
}

Write-Host "[Z-City] Extracting into $targetDir ..."
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($tmpZip)
try {
    $fullTarget = [System.IO.Path]::GetFullPath($targetDir)
    foreach ($entry in $zip.Entries) {
        if ([string]::IsNullOrEmpty($entry.Name)) { continue }
        $destPath = [System.IO.Path]::GetFullPath((Join-Path $fullTarget $entry.FullName))
        if (-not $destPath.StartsWith($fullTarget, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Blocked unsafe archive path: $($entry.FullName)"
        }
        $parent = Split-Path -Parent $destPath
        if (-not (Test-Path $parent)) {
            New-Item -ItemType Directory -Force -Path $parent | Out-Null
        }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destPath, $true)
    }
} finally {
    $zip.Dispose()
}

Remove-Item -Force -Path $tmpZip -ErrorAction SilentlyContinue
Write-Host "[Z-City] Done! Assets/zcity_pack ($Mode) is ready."
