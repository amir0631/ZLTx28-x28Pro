param(
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$ProjectPath = Join-Path $PSScriptRoot "src\CellPilot\CellPilot.csproj"
$OutputDir   = Join-Path $PSScriptRoot "dist"
$StagingDir  = Join-Path $PSScriptRoot "src\CellPilot\obj\publish-staging"

# Read version directly from CellPilot.csproj
[xml]$csproj = Get-Content $ProjectPath
$Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = "0.0.0" }

Write-Host "==> Checking .NET SDK (Building CellPilot $Version)..." -ForegroundColor Cyan
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "ERROR: .NET 8 SDK is not installed." -ForegroundColor Red
    Write-Host "Install it on Windows 11 with:" -ForegroundColor Yellow
    Write-Host "  winget install Microsoft.DotNet.SDK.8" -ForegroundColor White
    exit 1
}

dotnet --version

# Use a clean staging folder so user data in dist\ (CellPilot.config.json, profiles.json, telemetry.json) is NEVER deleted!
if (Test-Path $StagingDir) {
    Remove-Item $StagingDir -Recurse -Force
}
if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir | Out-Null
}

if ($SelfContained) {
    Write-Host "==> Publishing standalone single-file EXE (win-x64)..." -ForegroundColor Cyan
    dotnet publish $ProjectPath `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -o $StagingDir
    $TargetName = "CellPilot $Version Standalone.exe"
} else {
    Write-Host "==> Publishing lightweight single-file EXE (win-x64, framework-dependent)..." -ForegroundColor Cyan
    dotnet publish $ProjectPath `
        -c Release `
        -r win-x64 `
        --self-contained false `
        -p:PublishSingleFile=true `
        -o $StagingDir
    $TargetName = "CellPilot $Version.exe"
}

$BuiltExe = Join-Path $StagingDir "CellPilot.exe"
$VersionedExe = Join-Path $OutputDir $TargetName
if (Test-Path $BuiltExe) {
    Copy-Item -Path $BuiltExe -Destination $VersionedExe -Force
}

# Clean staging folder and any stray PDB files, preserving all *.json config & profile files in dist\
if (Test-Path $StagingDir) {
    Remove-Item $StagingDir -Recurse -Force -ErrorAction SilentlyContinue
}
Get-ChildItem -Path $OutputDir -Filter "*.pdb" -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host ""
Write-Host "Build complete! (User config & profiles in dist\ preserved)" -ForegroundColor Green
Write-Host "  $VersionedExe" -ForegroundColor White
