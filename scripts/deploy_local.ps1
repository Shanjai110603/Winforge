Get-Process -Name WinForge* -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
$targetDir = "$env:LOCALAPPDATA\Programs\WinForge"
if (Test-Path $targetDir) {
    Copy-Item -Path "dist\WinForge-Portable-win-x64\*" -Destination $targetDir -Recurse -Force
    Write-Host "DEPLOYED TO LOCALAPPDATA SUCCESSFULLY"
} else {
    Write-Host "No installed app found at $targetDir"
}
