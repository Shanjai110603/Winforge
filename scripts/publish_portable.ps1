# WinForge Native Windows 11 Suite - Portable Distribution Packager
# Unpackaged, local-first execution bundle

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path "$scriptDir\.."
$outputDir = "$repoRoot\dist\WinForge-Portable-win-x64"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " WinForge Windows 11 Suite - Portable Bundle Publisher" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

if (Test-Path $outputDir) {
    Write-Host "Cleaning previous portable release..." -ForegroundColor Yellow
    Remove-Item -Recurse -Force $outputDir
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

Write-Host "Publishing WinForge.Broker (Elevated Worker)..." -ForegroundColor Green
dotnet publish "$repoRoot\src\WinForge.Broker\WinForge.Broker.csproj" -c Release -r win-x64 --self-contained true -o $outputDir
if ($LASTEXITCODE -ne 0) { throw "WinForge.Broker could not be built" }

Write-Host "Publishing WinForge.App (Self-Contained + WindowsAppSDK 1.6 UI)..." -ForegroundColor Green
# The pages are built by tools of Visual Studio, so use its MSBuild where it can be found.
$msbuild = (Get-Command msbuild -ErrorAction SilentlyContinue).Source
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not $msbuild -and (Test-Path $vswhere)) { $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\**\Bin\MSBuild.exe | Select-Object -First 1 }
if ($msbuild) {
    & $msbuild "$repoRoot\src\WinForge.App\WinForge.App.csproj" -restore -t:Publish -v:minimal -p:Configuration=Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -p:PublishTrimmed=false "-p:PublishDir=$outputDir\"
} else {
    dotnet publish "$repoRoot\src\WinForge.App\WinForge.App.csproj" -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishTrimmed=false -o $outputDir
}
if ($LASTEXITCODE -ne 0) { throw "WinForge.App could not be built" }

# Ensure the freshest Release resources.pri and WinForge.App.pri are present in the output directory
$priCandidate = Get-ChildItem "$repoRoot\src\WinForge.App\bin\Release" -Recurse -Filter "WinForge.App.pri" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $priCandidate) {
    $priCandidate = Get-ChildItem "$repoRoot\src\WinForge.App\bin" -Recurse -Filter "WinForge.App.pri" | Where-Object { $_.FullName -like "*Release*" } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
}

if ($priCandidate) {
    Copy-Item -Force $priCandidate.FullName "$outputDir\resources.pri"
    Copy-Item -Force $priCandidate.FullName "$outputDir\WinForge.App.pri"
    Write-Host "Injected Release resources.pri package resource index successfully from $($priCandidate.FullName) ($($priCandidate.LastWriteTime), $($priCandidate.Length) bytes)." -ForegroundColor Green
} else {
    Write-Error "Could not find Release WinForge.App.pri to copy!"
    exit 1
}

if (Test-Path "$repoRoot\dist\test-publish") {
    Remove-Item -Recurse -Force "$repoRoot\dist\test-publish" -ErrorAction SilentlyContinue
}

if (Test-Path "$repoRoot\dist\broker-publish") {
    Remove-Item -Recurse -Force "$repoRoot\dist\broker-publish" -ErrorAction SilentlyContinue
}

Write-Host "Portable package completed successfully at: $outputDir" -ForegroundColor Cyan
Write-Host "Ready for local-first zero-telemetry execution: $outputDir\WinForge.App.exe" -ForegroundColor Green
