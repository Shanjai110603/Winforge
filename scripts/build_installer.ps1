# WinForge Windows 11 PowerTools - Setup Installer Builder
# Compiles Inno Setup script into WinForge-Setup-v1.0.0-x64.exe

param(
    [switch]$SkipPublish = $false
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path "$scriptDir\.."
$portableDir = "$repoRoot\dist\WinForge-Portable-win-x64"
$issPath = "$repoRoot\installer\winforge_setup.iss"
$outputExe = "$repoRoot\dist\WinForge-Setup-v1.0.0-x64.exe"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " WinForge Windows 11 Suite - Setup Executable Builder" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Verify portable package exists and refresh
if (-not $SkipPublish -or -not (Test-Path "$portableDir\WinForge.App.exe")) {
    Write-Host "Refreshing portable distribution with fresh Release build..." -ForegroundColor Yellow
    & "$scriptDir\publish_portable.ps1"
} else {
    Write-Host "Using existing portable distribution in $portableDir" -ForegroundColor Green
}

# 2. Locate ISCC.exe (Inno Setup Compiler)
$isccCandidates = @(
    "C:\Users\shanj\AppData\Local\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
)

$isccPath = $null
foreach ($candidate in $isccCandidates) {
    if (Test-Path $candidate) {
        $isccPath = $candidate
        break
    }
}

if (-not $isccPath) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) {
        $isccPath = $cmd.Source
    }
}

if (-not $isccPath) {
    Write-Error "Inno Setup Compiler (ISCC.exe) not found on system."
    exit 1
}

$tempOutDir = "$env:TEMP\WinForge-Setup-Build"
if (Test-Path $tempOutDir) {
    Remove-Item -Recurse -Force $tempOutDir -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Force -Path $tempOutDir | Out-Null

Write-Host "Found Inno Setup Compiler: $isccPath" -ForegroundColor Green
Write-Host "Compiling installer script: $issPath (Output target: $tempOutDir)" -ForegroundColor Cyan

# 3. Compile installer to temporary directory (bypassing OneDrive sync locks during EndUpdateResource)
& $isccPath "/O$tempOutDir" "$issPath"

if ($LASTEXITCODE -ne 0) {
    Write-Error "Inno Setup compilation failed with exit code $LASTEXITCODE."
    exit $LASTEXITCODE
}

$tempBuiltExe = "$tempOutDir\WinForge-Setup-v1.0.0-x64.exe"
if (-not (Test-Path $tempBuiltExe)) {
    Write-Error "Expected setup executable not found at $tempBuiltExe"
    exit 1
}

# Copy finished installer to dist/
Copy-Item -Force $tempBuiltExe $outputExe
Remove-Item -Recurse -Force $tempOutDir -ErrorAction SilentlyContinue

# 4. Verify output executable
if (Test-Path $outputExe) {
    $item = Get-Item $outputExe
    $sizeMb = [math]::Round($item.Length / 1MB, 2)
    $sha256 = (Get-FileHash -Path $outputExe -Algorithm SHA256).Hash

    Write-Host ""
    Write-Host "==========================================================" -ForegroundColor Green
    Write-Host " WinForge Setup Executable Built Successfully!" -ForegroundColor Green
    Write-Host "==========================================================" -ForegroundColor Green
    Write-Host "File Path : $outputExe" -ForegroundColor Cyan
    Write-Host "File Size : $sizeMb MB ($($item.Length) bytes)" -ForegroundColor Cyan
    Write-Host "SHA-256   : $sha256" -ForegroundColor Cyan
    Write-Host ""
} else {
    Write-Error "Expected setup executable not found at $outputExe"
    exit 1
}
