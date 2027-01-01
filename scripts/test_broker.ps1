# Checks that the elevated broker serves WinForge and refuses every other program.
# Needs an administrator prompt and a Release build of the broker. Used by the build workflow.
param([Parameter(Mandatory)][string]$BrokerFolder)

$ErrorActionPreference = "Stop"
$broker = Join-Path $BrokerFolder "WinForge.Broker.exe"
$work = Join-Path $env:TEMP ("winforge-broker-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
Copy-Item "$BrokerFolder\*" $work -Recurse
$broker = Join-Path $work "WinForge.Broker.exe"
# A stand-in for the app: PowerShell under the app's name, in the broker's folder.
$app = Join-Path $work "WinForge.App.exe"
Copy-Item "$PSHOME\powershell.exe" $app

$talk = @'
param($Broker, $Mode, $Scan)
$ErrorActionPreference = "Stop"
function Send($name, $request) {
    $pipe = New-Object IO.Pipes.NamedPipeClientStream(".", $name, "InOut")
    $pipe.Connect(8000)
    $writer = New-Object IO.StreamWriter($pipe); $writer.AutoFlush = $true
    $reader = New-Object IO.StreamReader($pipe)
    $writer.WriteLine($request)
    do { $line = $reader.ReadLine() } while ($line -and $line -match '"Progress":"')
    $pipe.Dispose()
    return $line
}
$name = "WinForge_Broker_" + [guid]::NewGuid().ToString("N")
$process = Start-Process $Broker "--pipe $name --client $PID" -PassThru
if ($Mode -eq "own") {
    $answer = Send $name '{"Id":"1","Method":"Ping"}'
    if ($answer -notmatch "Pong") { throw "WinForge was refused: $answer" }
    $parameters = (@{ RootPath = $Scan } | ConvertTo-Json -Compress) | ConvertTo-Json
    $answer = Send $name ('{"Id":"2","Method":"ScanStorage","ParametersJson":' + $parameters + '}')
    if ($answer -notmatch '"Success":true' -or $answer -notmatch "marker-folder") { throw "Scan failed: $answer" }
    # Now another program tries the same pipe.
    $intruder = Start-Process powershell.exe "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\intruder.ps1`" $name" -PassThru -Wait -WindowStyle Hidden
    if ($intruder.ExitCode -ne 7) { throw "Another program was not refused (code $($intruder.ExitCode))" }
    $answer = Send $name '{"Id":"3","Method":"Ping"}'
    if ($answer -notmatch "Pong") { throw "WinForge was refused after the intruder: $answer" }
    Set-Content "$PSScriptRoot\broker.pid" $process.Id
}
'@
Set-Content "$work\talk.ps1" $talk
Set-Content "$work\intruder.ps1" @'
param($name)
try {
    $pipe = New-Object IO.Pipes.NamedPipeClientStream(".", $name, "InOut")
    $pipe.Connect(8000)
    $writer = New-Object IO.StreamWriter($pipe); $writer.AutoFlush = $true
    $writer.WriteLine('{"Id":"1","Method":"Ping"}')
    $line = (New-Object IO.StreamReader($pipe)).ReadLine()
} catch { exit 7 }
if ($line) { exit 1 }
exit 7
'@

# 1. Started by something that is not WinForge: it must quit at once.
$name = "WinForge_Broker_" + [guid]::NewGuid().ToString("N")
$process = Start-Process $broker "--pipe $name --client $PID" -PassThru
$null = $process.Handle
if (-not $process.WaitForExit(15000)) { $process.Kill(); throw "The broker accepted a program that is not WinForge" }
if ($process.ExitCode -ne 2) { throw "Unexpected exit code $($process.ExitCode)" }
Write-Host "OK: refuses to start for another program"

# 2. Started by WinForge: serves it, scans, and refuses others.
New-Item -ItemType Directory "$work\scan\marker-folder" -Force | Out-Null
Set-Content "$work\scan\marker-folder\file.txt" "x"
$client = Start-Process $app "-NoProfile -ExecutionPolicy Bypass -File `"$work\talk.ps1`" `"$broker`" own `"$work\scan`"" -PassThru -NoNewWindow
$null = $client.Handle
if (-not $client.WaitForExit(90000)) { $client.Kill(); throw "The conversation with the broker hung" }
if ($client.ExitCode -ne 0) { throw "The conversation with the broker failed" }
Write-Host "OK: serves WinForge, scans, and refuses another program"

# 3. WinForge has closed, so the broker must be gone.
$id = [int](Get-Content "$work\broker.pid")
for ($i = 0; $i -lt 20 -and (Get-Process -Id $id -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
if (Get-Process -Id $id -ErrorAction SilentlyContinue) { Stop-Process -Id $id; throw "The broker outlived WinForge" }
Write-Host "OK: closes with WinForge"
