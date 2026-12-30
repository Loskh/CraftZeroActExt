<#
.SYNOPSIS
    Build the CraftZero core library and the ACT plugin, then assemble dist/CraftZeroExtension.
.PARAMETER CraftZeroDir
    CraftZero checkout that provides craftzero_inference.dll and the C# binding.
.PARAMETER Model
    v2r_xp04_nj025_750.safetensors to bundle. Optional; the plugin needs it next to its DLL.
.PARAMETER ActDir
    ACT install that provides the reference assemblies.
#>
param(
    [string]$CraftZeroDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "CraftZero-Public-release"),
    [string]$Model = "",
    [string]$ActDir = "D:\Games\FFXIV_Utils\ACT",
    [string]$OutDir = (Join-Path $PSScriptRoot "dist\CraftZeroExtension")
)

$ErrorActionPreference = "Stop"
$CraftZeroDir = (Resolve-Path $CraftZeroDir).Path

# Native tools report progress on stderr. Check exit codes instead of stderr records.
function Invoke-Native([string]$Label, [scriptblock]$Command) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { & $Command } finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) { throw "$Label failed with exit code $LASTEXITCODE" }
}

Write-Host "=== Core library ($CraftZeroDir) ===" -ForegroundColor Cyan
Invoke-Native "cargo build" {
    cargo build --locked --release --manifest-path (Join-Path $CraftZeroDir "inference\Cargo.toml") `
        -p craftzero-inference --features "catalog,long-crafts,v8-tablefree-default"
}

Write-Host "=== ACT plugin ===" -ForegroundColor Cyan
$bin = Join-Path $PSScriptRoot "src\bin\Release\net48"
Invoke-Native "dotnet build" {
    dotnet build (Join-Path $PSScriptRoot "src\CraftZeroExtension.csproj") -c Release `
        "-p:CraftZeroDir=$CraftZeroDir" "-p:ActDir=$ActDir"
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
foreach ($name in "CraftZeroExtension.dll", "craftzero_inference.dll", "raphael_catalog.json") {
    Copy-Item -Force (Join-Path $bin $name) $OutDir
}
$overlayOut = Join-Path $OutDir "overlay"
New-Item -ItemType Directory -Force -Path $overlayOut | Out-Null
Copy-Item -Force (Join-Path $PSScriptRoot "overlay\*") $overlayOut
if ($Model) {
    Copy-Item -Force $Model (Join-Path $OutDir "v2r_xp04_nj025_750.safetensors")
} elseif (-not (Test-Path (Join-Path $OutDir "v2r_xp04_nj025_750.safetensors"))) {
    Write-Warning "No model bundled. Copy v2r_xp04_nj025_750.safetensors into $OutDir."
}
Write-Host "Plugin ready in $OutDir" -ForegroundColor Green
