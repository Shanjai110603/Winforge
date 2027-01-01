# Installs WinForge for the current user, uses the installed app, and uninstalls it again.
# For a test machine: see test_app_ui.ps1 for what it does to the current user's settings.
param([Parameter(Mandatory)] [string]$Setup)
$ErrorActionPreference = "Stop"

$folder = Join-Path $env:LOCALAPPDATA "Programs\WinForge"
$run = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$menu = "HKCU:\Software\Classes\Directory\Background\shell\WinForge"
function Get-StartEntry { (Get-ItemProperty $run -ErrorAction SilentlyContinue).WinForge }

$install = Start-Process $Setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /TASKS="startup"' -PassThru -Wait
if ($install.ExitCode -ne 0) { throw "The installer failed with code $($install.ExitCode)" }
foreach ($file in "WinForge.App.exe", "WinForge.Broker.exe", "unins000.exe") {
    if (-not (Test-Path "$folder\$file")) { throw "$file was not installed" }
}
if ((Get-StartEntry) -ne "`"$folder\WinForge.App.exe`" --minimized") { throw "Start with Windows is wrong: $(Get-StartEntry)" }
Write-Host "Installed $(@(Get-ChildItem $folder -Recurse -File).Count) files."

& "$PSScriptRoot\test_app_ui.ps1" -Exe "$folder\WinForge.App.exe"
& "$PSScriptRoot\test_broker.ps1" $folder

# What the app's settings write, and uninstalling has to remove
New-Item "$menu\command" -Force | Out-Null

$remove = Start-Process "$folder\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
if ($remove.ExitCode -ne 0) { throw "Uninstalling failed with code $($remove.ExitCode)" }
$until = (Get-Date).AddSeconds(30)
while ((Test-Path "$folder\WinForge.App.exe") -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 500 }
if (Test-Path "$folder\WinForge.App.exe") { throw "The app is still there after uninstalling" }
if (Get-StartEntry) { throw "WinForge would still start with Windows" }
if (Test-Path $menu) { throw "The Explorer menu entry is still there" }
Write-Host "Installed, used and removed."
