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
# Files of our own to delete: copies, which the app calls safe
$work = Join-Path $env:USERPROFILE ("winforge-delete-test-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
foreach ($n in 1..5) {
    [System.IO.File]::WriteAllBytes("$work\file$n.bin", (New-Object byte[] (2MB + $n)))
    Copy-Item "$work\file$n.bin" "$work\file$n (1).bin"
}
Add-Type -Namespace Native -Name Input -MemberDefinition @"
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, System.UIntPtr extra);
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, System.UIntPtr extra);
"@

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
function Find-Named([string]$pattern, $type) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($uia::ControlTypeProperty, $type)
    $window.FindAll($descendants, $condition) | Where-Object { try { $_.Current.Name -like $pattern } catch { $false } } | Select-Object -First 1
}
function Press([string]$pattern) {
    if (-not (Wait-For { $b = Find-Named $pattern ([System.Windows.Automation.ControlType]::Button); $null -ne $b -and $b.Current.IsEnabled } 20)) { throw "No usable button '$pattern'" }
    (Find-Named $pattern ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
# Scrolls until the tick box of a row is on the screen, and returns where it is
function Show-Row([string]$name) {
    $type = [System.Windows.Automation.ControlType]::CheckBox
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $pattern = [System.Windows.Automation.ScrollPattern]::Pattern
    # The page itself, and not the list in it, is the largest thing that scrolls. The menu is taller, but narrow
    $page = $window.FindAll($descendants, (New-Object System.Windows.Automation.PropertyCondition($uia::IsScrollPatternAvailableProperty, $true))) |
        Where-Object { $_.GetCurrentPattern($pattern).Current.VerticallyScrollable } | Sort-Object { $b = $_.Current.BoundingRectangle; if ($b.IsEmpty -or [double]::IsInfinity($b.Width)) { 0 } else { $b.Width * $b.Height } } -Descending | Select-Object -First 1
    $seen = @()
    foreach ($percent in @(-1) + (0..25 | ForEach-Object { $_ * 4 })) {
        if ($percent -ge 0) { if ($null -eq $page) { break }; $page.GetCurrentPattern($pattern).SetScrollPercent(-1, $percent); Start-Sleep -Milliseconds 300 }
        $box = Find-Named $name $type
        if ($null -eq $box) { $seen += "${percent} percent: no box"; continue }
        $r = $box.Current.BoundingRectangle
        if (-not $r.IsEmpty -and -not [double]::IsInfinity($r.Top) -and $r.Height -gt 10 -and $r.Top -gt ($screen.Top + 120) -and $r.Bottom -lt ($screen.Bottom - 20)) { return $r }
        $seen += "${percent} percent: $r"
    }
    Write-Host "Screen $screen, page $($page.Current.ClassName) $($page.Current.BoundingRectangle)"
    $seen | ForEach-Object { Write-Host $_ }
    Write-Screen "95 row not found"
    throw "The row '$name' could not be brought on the screen"
}
# A real click on the name of a row, not on its tick box
function Click-Row([string]$name, [switch]$Shift) {
    $r = Show-Row $name
    $null = [Native.Input]::SetCursorPos([int]($r.Left + 200), [int]($r.Top + $r.Height / 2))
    Start-Sleep -Milliseconds 200
    if ($Shift) { [Native.Input]::keybd_event(0x10, 0x2A, 0, [UIntPtr]::Zero) }
    [Native.Input]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Native.Input]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 200
    if ($Shift) { [Native.Input]::keybd_event(0x10, 0x2A, 2, [UIntPtr]::Zero) }
    Start-Sleep -Milliseconds 300
}
# The screen as text in the log, for reading where the picture files cannot be downloaded
function Write-Screen([string]$name) {
    Save-Screen $name
    $picture = [System.Drawing.Image]::FromFile((Join-Path (Resolve-Path $Screenshots) "$name.png"))
    $memory = New-Object System.IO.MemoryStream
    $picture.Save($memory, [System.Drawing.Imaging.ImageFormat]::Jpeg)
    $picture.Dispose()
    Write-Host "PICTURE $name $([Convert]::ToBase64String($memory.ToArray()))"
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
    $second = Start-Process $Exe -ArgumentList '--dir', ('"{0}"' -f $work) -PassThru
    if (-not (Wait-For { $second.HasExited } 30)) { $problems += "A second copy kept running"; Stop-Process -Id $second.Id -Force }
    if (@(Get-Process $name -ErrorAction SilentlyContinue).Count -ne 1) { $problems += "More than one copy is running" }
    $box = New-Object System.Windows.Automation.PropertyCondition($uia::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)
    $handed = Wait-For { @($window.FindAll($descendants, $box) | Where-Object { try { $_.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq $work } catch { $false } }).Count -gt 0 } 20
    if (-not $handed) { $problems += "The folder from the second copy was not opened" }
    Save-Screen "98 second copy"

    # Delete one file with its own button, then several with Shift
    if ($handed) {
        Press "Find deletable files"
        if (-not (Wait-For { $null -ne (Find-Named "file5 (1).bin" ([System.Windows.Automation.ControlType]::CheckBox)) } 30)) { throw "The copies were not suggested" }
        Press "Delete file5 (1).bin"
        Press "Move to Recycle Bin"
        if (-not (Wait-For { -not (Test-Path "$work\file5 (1).bin") } 20)) { $problems += "The Delete button of a row did not delete" }

        # Same kind, so sorted by size: 4, 3, 2, 1
        Click-Row "file4 (1).bin"
        Save-Screen "96 one row"
        if ($null -eq (Find-Named "Delete selected (1,*" ([System.Windows.Automation.ControlType]::Text))) { $problems += "A click on a row did not select it" }
        Click-Row "file2 (1).bin" -Shift
        Write-Screen "97 rows with shift"
        if ($null -eq (Find-Named "Delete selected (3,*" ([System.Windows.Automation.ControlType]::Text))) { $problems += "Shift did not select the rows between" }
        $delete = Find-Named "Delete selected (*" ([System.Windows.Automation.ControlType]::Button)
        if ($null -eq $delete) { $problems += "No button to delete the selection" }
        else {
            $delete.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Press "Move to Recycle Bin"
            $null = Wait-For { @(Get-ChildItem $work).Count -eq 6 } 20
        }
        $left = (@(Get-ChildItem $work | Sort-Object Name).Name) -join ", "
        if ($left -ne "file1 (1).bin, file1.bin, file2.bin, file3.bin, file4.bin, file5.bin") { $problems += "Wrong files left: $left" }
        else { Write-Host "Deleted exactly the selected files." }
    }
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
    $problems | ForEach-Object { Write-Host "PROBLEM SO FAR: $_" }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force; $app.WaitForExit() }
    Start-Sleep 1
    $errors = @(Get-ChildItem $logs -Filter *.log -ErrorAction SilentlyContinue | Get-Content | Select-String '\[(ERR|FTL|WRN)\]' -Context 0, 6)
    $errors | ForEach-Object { Write-Host $_ }
}
$serious = @($errors | Where-Object { $_.Line -match '\[(ERR|FTL)\]' })
if ($serious.Count -gt 0) { $problems += "$($serious.Count) errors in the log" }
if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "PROBLEM: $_" }; throw "$($problems.Count) problems" }
Write-Host "All $($pages.Count) pages opened."
