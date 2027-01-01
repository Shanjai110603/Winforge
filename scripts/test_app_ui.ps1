# Starts the built app and uses it like a person would: opens the search with Alt+Space, goes to
# every page, and saves the settings. Fails if the app closes, a page does not open or the app logs an error.
# For a test machine: it types on the keyboard and saves settings of the current user.
param(
    [Parameter(Mandatory)] [string]$Exe,
    [string]$Screenshots = (Join-Path $env:TEMP "winforge-pages")
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
New-Item -ItemType Directory $Screenshots -Force | Out-Null

$logs = Join-Path $env:LOCALAPPDATA "WinForge\logs"
if (Test-Path $logs) { Remove-Item "$logs\*.log" -ErrorAction SilentlyContinue }

# What to type in the search, and a text only that page shows
$pages = [ordered]@{
    "Telemetry Dashboard"     = "*"
    "Storage Analyzer Studio" = "*"
    "File Intelligence"       = "*"
    "Deep Uninstall"          = "*"
    "Process & RAM Manager"   = "*"
    "Fix My PC"               = "*"
    "Input Studio"            = "Key Chords*"
    "Window Manager"          = "*"
    "Clipboard Studio"        = "*"
    "Screen Tools"            = "*"
    "Developer Center"        = "*"
    "Network Diagnostics"     = "*"
    "Security Health"         = "*checks passed*"
    "Smart Log Monitor"       = "*"
    "Safe Sandbox"            = "*"
    "Audio Studio"            = "*volume mixer*"
    "Privacy & Telemetry"     = "*"
    "Gaming Optimization"     = "Power mode"
    "Automation Studio"       = "*"
    "Plugin Center"           = "WinForge cannot run plugins yet*"
    "Audit Log"               = "*"
    "WinForge Settings"       = "Save Preferences"
}

$uia = [System.Windows.Automation.AutomationElement]
$everything = [System.Windows.Automation.Condition]::TrueCondition
$descendants = [System.Windows.Automation.TreeScope]::Descendants

function Get-Names($window) { @($window.FindAll($descendants, $everything) | ForEach-Object { try { $_.Current.Name } catch { } } | Where-Object { $_ }) }
function Wait-For([scriptblock]$condition, [int]$seconds = 20) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 250 }
    return $false
}
function Save-Screen([string]$name) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen(0, 0, 0, 0, $bitmap.Size)
    $bitmap.Save((Join-Path $Screenshots ("$name.png" -replace '[^\w\. -]', '')))
    $graphics.Dispose(); $bitmap.Dispose()
}
function Test-SearchOpen { $null -ne $window.FindFirst($descendants, (New-Object System.Windows.Automation.PropertyCondition($uia::AutomationIdProperty, "PaletteSearchBox"))) }

$problems = @()
$app = Start-Process $Exe -PassThru
try {
    if (-not (Wait-For { $app.Refresh(); $app.HasExited -or $app.MainWindowHandle -ne 0 } 60) -or $app.HasExited) { throw "WinForge did not open a window" }
    $window = $uia::FromHandle($app.MainWindowHandle)
    Start-Sleep 3
    Save-Screen "00 start"

    $number = 0
    foreach ($page in $pages.GetEnumerator()) {
        $number++
        [System.Windows.Forms.SendKeys]::SendWait("% ")
        if (-not (Wait-For { Test-SearchOpen } 10)) { $problems += "Alt+Space did not open the search before '$($page.Key)'"; Save-Screen "$number no search"; continue }
        Start-Sleep -Milliseconds 400
        [System.Windows.Forms.SendKeys]::SendWait($page.Key)
        Start-Sleep -Milliseconds 400
        if ($number -eq 1) { Save-Screen "00 search" }
        [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")

        if (-not (Wait-For { -not (Test-SearchOpen) } 10)) { $problems += "Enter did not run '$($page.Key)'"; [System.Windows.Forms.SendKeys]::SendWait("{ESC}") }
        $seen = Wait-For { @(Get-Names $window | Where-Object { $_ -like $page.Value }).Count -gt 0 } 20
        Start-Sleep 1
        Save-Screen ("{0:00} {1}" -f $number, $page.Key)
        if ($app.HasExited) { throw "WinForge closed on '$($page.Key)'" }
        if (-not $seen) { $problems += "'$($page.Key)' does not show '$($page.Value)'" }
        Write-Host ("{0}: {1} texts" -f $page.Key, (Get-Names $window).Count)
    }

    # A second copy must hand over its request and close. Explorer's menu works this way.
    $name = [System.IO.Path]::GetFileNameWithoutExtension($Exe)
    $second = Start-Process $Exe -ArgumentList '--dir', ('"{0}"' -f $env:windir) -PassThru
    if (-not (Wait-For { $second.HasExited } 30)) { $problems += "A second copy kept running"; Stop-Process -Id $second.Id -Force }
    if (@(Get-Process $name -ErrorAction SilentlyContinue).Count -ne 1) { $problems += "More than one copy is running" }
    $box = New-Object System.Windows.Automation.PropertyCondition($uia::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)
    $handed = Wait-For { @($window.FindAll($descendants, $box) | Where-Object { try { $_.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq $env:windir } catch { $false } }).Count -gt 0 } 20
    if (-not $handed) { $problems += "The folder from the second copy was not opened" }
    Save-Screen "98 second copy"
    [System.Windows.Forms.SendKeys]::SendWait("% ")
    if (Wait-For { Test-SearchOpen } 10) { Start-Sleep -Milliseconds 400; [System.Windows.Forms.SendKeys]::SendWait("WinForge Settings"); Start-Sleep -Milliseconds 400; [System.Windows.Forms.SendKeys]::SendWait("{ENTER}"); Start-Sleep 2 }

    # Now on the settings page
    $save = $window.FindFirst($descendants, (New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($uia::NameProperty, "Save Preferences")),
        (New-Object System.Windows.Automation.PropertyCondition($uia::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))))
    if ($null -eq $save) { $problems += "No save button" }
    else {
        $combo = $window.FindFirst($descendants, (New-Object System.Windows.Automation.PropertyCondition($uia::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))
        if ($null -eq $combo) { $problems += "No theme choice" }
        else {
            $combo.SetFocus()
            [System.Windows.Forms.SendKeys]::SendWait("{END}")
            Start-Sleep -Milliseconds 300
        }
        $save.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        if (-not (Wait-For { @(Get-Names $window | Where-Object { $_ -like "*Saved*" }).Count -gt 0 } 20)) { $problems += "Settings did not say they were saved" }
        Start-Sleep 1
        Save-Screen "99 dark theme"
    }

    $app.Refresh()
    if ($app.HasExited) { throw "WinForge closed by itself" }
}
finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force; $app.WaitForExit() }
    Start-Sleep 1
    $errors = @(Get-ChildItem $logs -Filter *.log -ErrorAction SilentlyContinue | Get-Content | Select-String '\[(ERR|FTL|WRN)\]' -Context 0, 6)
    $errors | ForEach-Object { Write-Host $_ }
}
$serious = @($errors | Where-Object { $_.Line -match '\[(ERR|FTL)\]' })
if ($serious.Count -gt 0) { $problems += "$($serious.Count) errors in the log" }
if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "PROBLEM: $_" }; throw "$($problems.Count) problems" }
Write-Host "All $($pages.Count) pages opened."
