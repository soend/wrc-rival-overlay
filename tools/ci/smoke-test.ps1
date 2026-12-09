<#
.SYNOPSIS
Starts the standalone app from its zip on a GitHub-hosted Windows runner and checks that it comes up. For the release
workflow only.

.DESCRIPTION
Unzips the app, which is WrcRivalOverlay.exe and nothing else, starts it with no DLL beside it, waits for the tower
page on http://127.0.0.1:8889/ and checks that the app is still running 10 seconds later. Then it visits the four tabs
through UI Automation, takes a screenshot of the desktop and dumps the window's UI Automation tree as text for each,
and tries the exit question. Everything it sees goes into -OutDir, which the workflow uploads even when this script
fails.

The job fails when the zip holds anything but the exe, the exe exits early, the page never answers, UI Automation does
not load, the main window never appears, the app's log does not say it unpacked its DLLs from the exe, or the log or
crash.txt holds an unhandled exception, or cannot be read. Anything that goes wrong with
the tabs, the screenshots, the tree dumps or the exit question is a warning.

The app finds its data folder through Environment.GetFolderPath(LocalApplicationData), which an environment variable
does not redirect. So it uses the runner's own %LOCALAPPDATA%\WrcRivalOverlay, which does not exist on a fresh runner.

It runs in PowerShell 7 and in Windows PowerShell 5.1.

.PARAMETER Zip
WrcRivalOverlay-Standalone-<version>.zip.

.PARAMETER OutDir
Where the screenshots, logs and text files go. It is created if missing.

.PARAMETER Dark
Puts the runner's user in Windows' dark mode before the app starts, so the screenshots show the window as the
mock-up draws it. The hosted runner starts in light mode, and the app reads the mode when it starts.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Zip,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [switch]$Dark
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$WindowTitle = 'WRC rival tower'
$ExitTitle = 'Exit WRC rival tower?'
$PageUrl = 'http://127.0.0.1:8889/'
$Port = 8889

New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path
$notesFile = Join-Path $OutDir 'smoke-test.log'
$failures = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

function Write-Note([string]$text) {
    $line = (Get-Date -Format 'HH:mm:ss.fff') + ' ' + $text
    Write-Host $line
    Add-Content -LiteralPath $notesFile -Value $line -Encoding UTF8
}

function Add-Failure([string]$text) {
    $failures.Add($text)
    Write-Note "FAILURE: $text"
    Write-Host "::error::$text"
}

function Add-Warning([string]$text) {
    $warnings.Add($text)
    Write-Note "WARNING: $text"
    Write-Host "::warning::$text"
}

function Save-Text([string]$name, [string[]]$lines) {
    # Windows PowerShell 5.1 refuses an empty -Value.
    if ($null -eq $lines -or $lines.Length -eq 0) { $lines = @('(nothing)') }
    Set-Content -LiteralPath (Join-Path $OutDir $name) -Value $lines -Encoding UTF8
}

# Win32 calls the script needs: physical pixels for the screenshots, the window to the front, and a mouse click
# when a tab does not take UI Automation's select.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SmokeWin
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
'@
try { [SmokeWin]::SetProcessDPIAware() | Out-Null } catch { Add-Warning "SetProcessDPIAware failed: $($_.Exception.Message)" }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, System.Net.Http

function Get-ScreenText {
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    "$($screen.Width) by $($screen.Height) at $($screen.Left),$($screen.Top)"
}

function Save-Screenshot([string]$name) {
    try {
        $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bitmap = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.CopyFromScreen($screen.Left, $screen.Top, 0, 0, $bitmap.Size)
            $bitmap.Save((Join-Path $OutDir $name), [System.Drawing.Imaging.ImageFormat]::Png)
            Write-Note "Saved $name"
        }
        finally {
            $graphics.Dispose()
            $bitmap.Dispose()
        }
    }
    catch {
        Add-Warning "Screenshot $name failed: $($_.Exception.Message)"
    }
}

# The three values WPF UI 4.3.0 reads to choose light or dark, in its order: the theme file's name first, then the
# apps switch, then the system switch. The app itself lets the apps switch win. All three say dark, so either way
# the window opens dark. The runner is thrown away after the job, so nothing is put back.
function Set-DarkMode {
    $themes = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes'
    $personalize = Join-Path $themes 'Personalize'
    if (-not (Test-Path -LiteralPath $personalize)) { New-Item -Path $personalize -Force | Out-Null }
    Set-ItemProperty -LiteralPath $themes -Name 'CurrentTheme' -Value (Join-Path $env:WINDIR 'resources\Themes\dark.theme') -Type String
    Set-ItemProperty -LiteralPath $personalize -Name 'AppsUseLightTheme' -Value 0 -Type DWord
    Set-ItemProperty -LiteralPath $personalize -Name 'SystemUsesLightTheme' -Value 0 -Type DWord
    $current = (Get-ItemProperty -LiteralPath $themes).CurrentTheme
    $values = Get-ItemProperty -LiteralPath $personalize
    Write-Note "Dark mode: CurrentTheme=$current AppsUseLightTheme=$($values.AppsUseLightTheme) SystemUsesLightTheme=$($values.SystemUsesLightTheme)"
}

function Test-PortListening {
    $null -ne (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
}

$http = New-Object System.Net.Http.HttpClient
$http.Timeout = [TimeSpan]::FromSeconds(3)

function Get-Page {
    try {
        $response = $http.GetAsync($PageUrl).GetAwaiter().GetResult()
        $bytes = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        [pscustomobject]@{ Status = [int]$response.StatusCode; Bytes = $bytes; Error = '' }
    }
    catch {
        [pscustomobject]@{ Status = 0; Bytes = [byte[]]@(); Error = $_.Exception.GetBaseException().Message }
    }
}

# UI Automation helpers. The assemblies load after the app has started, so the page check runs even when they fail.
function New-PropertyCondition($property, $value) {
    New-Object System.Windows.Automation.PropertyCondition($property, $value)
}

function New-AndCondition([object[]]$conditions) {
    [System.Windows.Automation.AndCondition]::new([System.Windows.Automation.Condition[]]$conditions)
}

# Looks among the desktop's windows and, when $owner is given, among the windows it owns. WPF puts a window with an
# Owner, such as the exit question, under its owner in UI Automation.
function Find-AppWindow([int]$processId, [string]$name, [int]$seconds, $owner = $null) {
    $ae = [System.Windows.Automation.AutomationElement]
    $children = [System.Windows.Automation.TreeScope]::Children
    $condition = New-AndCondition @(
        (New-PropertyCondition $ae::ProcessIdProperty $processId),
        (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Window)),
        (New-PropertyCondition $ae::NameProperty $name))
    $deadline = (Get-Date).AddSeconds($seconds)
    do {
        $found = $ae::RootElement.FindFirst($children, $condition)
        if ($null -eq $found -and $null -ne $owner) { $found = $owner.FindFirst($children, $condition) }
        if ($null -ne $found) { return $found }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Show-AppWindow($element) {
    try {
        $handle = [IntPtr]$element.Current.NativeWindowHandle
        if ([SmokeWin]::IsIconic($handle)) { [SmokeWin]::ShowWindow($handle, 9) | Out-Null }
        # Already in front. An Alt tap now would only show the window's access keys.
        if ([SmokeWin]::GetForegroundWindow() -eq $handle) { return }
        # Windows lets a process bring another one's window to the front only right after input. A tap of Alt counts.
        [SmokeWin]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
        [SmokeWin]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
        [SmokeWin]::SetForegroundWindow($handle) | Out-Null
        Start-Sleep -Milliseconds 700
        if ([SmokeWin]::GetForegroundWindow() -ne $handle) {
            Add-Warning "'$($element.Current.Name)' did not come to the front, so the screenshot may show something on top of it."
        }
    }
    catch {
        Add-Warning "Bringing the window to the front failed: $($_.Exception.Message)"
    }
}

function Format-Element($element) {
    $current = $element.Current
    $name = ([string]$current.Name) -replace "`r", '\r' -replace "`n", '\n'
    "{0} name='{1}' id='{2}' enabled={3} offscreen={4}" -f $current.ControlType.ProgrammaticName, $name,
        $current.AutomationId, $current.IsEnabled, $current.IsOffscreen
}

# Stops at 3000 elements or after $seconds, whichever comes first. WebView2's pages bring Chromium's tree, where each
# element costs calls into another process, and the step's timeout would end the script before it collects the logs.
function Save-Tree($root, [string]$name, [int]$seconds = 30) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $lines = New-Object System.Collections.Generic.List[string]
    $limit = 3000
    $deadline = (Get-Date).AddSeconds($seconds)
    $late = $false
    $stack = New-Object System.Collections.Generic.Stack[object]
    $stack.Push(@($root, 0))
    while ($stack.Count -gt 0 -and $lines.Count -lt $limit) {
        if ((Get-Date) -gt $deadline) { $late = $true; break }
        $item = $stack.Pop()
        $element = $item[0]
        $depth = $item[1]
        try {
            $lines.Add(('  ' * $depth) + (Format-Element $element))
            if ($depth -ge 40) { continue }
            $children = New-Object System.Collections.Generic.List[object]
            $child = $walker.GetFirstChild($element)
            while ($null -ne $child -and ($lines.Count + $children.Count) -lt $limit) {
                if ((Get-Date) -gt $deadline) { $late = $true; break }
                $children.Add($child)
                $child = $walker.GetNextSibling($child)
            }
            for ($i = $children.Count - 1; $i -ge 0; $i--) { $stack.Push(@($children[$i], ($depth + 1))) }
        }
        catch {
            $lines.Add(('  ' * $depth) + "(element gone: $($_.Exception.Message))")
        }
    }
    if ($late) { $lines.Add("(stopped after $seconds seconds, so the tree is incomplete)") }
    elseif ($lines.Count -ge $limit -or $stack.Count -gt 0) { $lines.Add("(stopped at $limit elements, so the tree is incomplete)") }
    Save-Text $name $lines
    Write-Note "Saved $name with $($lines.Count) lines"
}

function Select-Tab($window, [string]$name) {
    $ae = [System.Windows.Automation.AutomationElement]
    $condition = New-AndCondition @(
        (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::TabItem)),
        (New-PropertyCondition $ae::NameProperty $name))
    $tab = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if ($null -eq $tab) { throw "no TabItem named '$name'" }
    # The app's tabs are a WPF TabControl, whose TabItems take SelectionItemPattern.
    $pattern = $null
    if ($tab.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
        Start-Sleep -Milliseconds 300
        if ($pattern.Current.IsSelected) { return 'SelectionItemPattern' }
    }
    # A click on the tab's middle, for when the pattern is missing or did not select it.
    $box = $tab.Current.BoundingRectangle
    [SmokeWin]::SetCursorPos([int]($box.X + $box.Width / 2), [int]($box.Y + $box.Height / 2)) | Out-Null
    [SmokeWin]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero)
    [SmokeWin]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    if ($null -ne $pattern -and -not $pattern.Current.IsSelected) { throw "neither select nor a click selected '$name'" }
    return 'a mouse click'
}

$process = $null
$started = $null
$dataFolder = Join-Path $env:LOCALAPPDATA 'WrcRivalOverlay'
try {
    Write-Note "PowerShell $($PSVersionTable.PSVersion) on $([Environment]::OSVersion.VersionString)"

    # The hosted runner's desktop is 1024 by 768. A larger one shows the whole window.
    try {
        Set-DisplayResolution -Width 1920 -Height 1080 -Force -ErrorAction Stop
        Start-Sleep -Seconds 2
        Write-Note 'Set-DisplayResolution 1920 by 1080 ran'
    }
    catch {
        Write-Note "Set-DisplayResolution failed, so the desktop stays as it is: $($_.Exception.Message)"
    }
    Write-Note "Desktop: $(Get-ScreenText)"

    $runtime = New-Object System.Collections.Generic.List[string]
    foreach ($key in 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
                     'HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
                     'HKCU:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}') {
        $entry = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
        $pv = if ($null -ne $entry -and $entry.PSObject.Properties['pv']) { $entry.pv } else { '' }
        $runtime.Add($(if ($pv) { "installed, version $pv, at $key" } else { "not found at $key" }))
    }
    Save-Text 'webview2-runtime.txt' $runtime
    $runtime | ForEach-Object { Write-Note "WebView2 runtime: $_" }

    $unzipped = Join-Path $env:RUNNER_TEMP 'smoke-app'
    if (Test-Path -LiteralPath $unzipped) { Remove-Item -LiteralPath $unzipped -Recurse -Force }
    Expand-Archive -LiteralPath $Zip -DestinationPath $unzipped
    $listing = Get-ChildItem -LiteralPath $unzipped -Recurse -File | Sort-Object FullName | ForEach-Object {
        '{0,10}  {1}' -f $_.Length, $_.FullName.Substring($unzipped.Length + 1)
    }
    Save-Text 'app-files.txt' $listing
    $exe = Join-Path $unzipped 'WrcRivalOverlay.exe'
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "The zip has no WrcRivalOverlay.exe" }
    # The app is one file. A DLL beside the exe would also hide a fault in how the exe unpacks its own.
    if (@($listing).Count -ne 1) { Add-Failure "The zip holds $(@($listing).Count) files, expected only WrcRivalOverlay.exe" }

    if ($Dark) {
        try { Set-DarkMode } catch { Add-Warning "Switching to dark mode failed, so the app may open light: $($_.Exception.Message)" }
    }

    Write-Note "Data folder $dataFolder exists before the start: $(Test-Path -LiteralPath $dataFolder)"
    if (Test-PortListening) { Add-Warning "Something already listens on port $Port before the app starts" }

    $started = Get-Date
    $process = Start-Process -FilePath $exe -WorkingDirectory $unzipped -PassThru
    # Holding the handle keeps ExitCode readable after the process ends.
    $null = $process.Handle
    Write-Note "Started WrcRivalOverlay.exe, process $($process.Id)"

    $page = $null
    $deadline = $started.AddSeconds(30)
    while ($true) {
        if ($process.HasExited) { break }
        $page = Get-Page
        if ($page.Status -eq 200) { break }
        if ((Get-Date) -gt $deadline) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($process.HasExited) {
        Add-Failure "WrcRivalOverlay.exe exited early, with code $($process.ExitCode), $([int]((Get-Date) - $started).TotalSeconds) seconds after the start"
    }
    elseif ($null -eq $page -or $page.Status -ne 200) {
        $what = if ($null -eq $page) { 'no answer' } elseif ($page.Status -eq 0) { $page.Error } else { "status $($page.Status)" }
        Add-Failure "$PageUrl did not answer 200 within 30 seconds: $what"
        # The app says why in a message box when it cannot load its DLLs, and writes no log then.
        Save-Screenshot '00-no-page.png'
    }
    else {
        Write-Note "$PageUrl answered 200 after $([math]::Round(((Get-Date) - $started).TotalSeconds, 1)) seconds"
    }
    if ($null -ne $page) {
        $head = [System.Text.Encoding]::UTF8.GetString($page.Bytes, 0, [math]::Min(300, $page.Bytes.Length))
        Save-Text 'page.txt' @("GET $PageUrl", "Status: $($page.Status)", "Error: $($page.Error)",
            "Length: $($page.Bytes.Length) bytes", 'First 300 bytes:', $head)
    }

    if ($failures.Count -eq 0) {
        Start-Sleep -Seconds 10
        if ($process.HasExited) {
            Add-Failure "WrcRivalOverlay.exe exited within 10 seconds of the page answering, with code $($process.ExitCode)"
        }
        else {
            Write-Note 'Still running 10 seconds after the page answered'
        }
    }

    if (-not $process.HasExited) {
        $window = $null
        try {
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            $window = Find-AppWindow $process.Id $WindowTitle 20
            if ($null -eq $window) { Add-Failure "No window titled '$WindowTitle' appeared for the app's process within 20 seconds" }
        }
        catch {
            Add-Failure "UI Automation failed, so the window, the tabs and the exit question went unchecked: $($_.Exception.Message)"
        }

        if ($null -eq $window) {
            Save-Screenshot '01-desktop.png'
        }
        else {
            Show-AppWindow $window
            Save-Screenshot '01-dashboard.png'
            try { Save-Tree $window 'tree-1-dashboard.txt' } catch { Add-Warning "Tree dump of Dashboard failed: $($_.Exception.Message)" }

            $number = 2
            foreach ($tab in 'Tower', 'Appearance', 'More') {
                try {
                    $how = Select-Tab $window $tab
                    Write-Note "Selected $tab with $how"
                    # The views with a browser need a moment to draw.
                    Start-Sleep -Seconds 3
                }
                catch {
                    Add-Warning "Could not select the $tab tab: $($_.Exception.Message)"
                }
                Show-AppWindow $window
                Save-Screenshot ('{0:00}-{1}.png' -f $number, $tab.ToLowerInvariant())
                try { Save-Tree $window ('tree-{0}-{1}.txt' -f $number, $tab.ToLowerInvariant()) } catch { Add-Warning "Tree dump of $tab failed: $($_.Exception.Message)" }
                $number++
            }
        }

        if ($process.HasExited) {
            Add-Failure "WrcRivalOverlay.exe exited while the tabs were visited, with code $($process.ExitCode)"
        }
        elseif ($null -ne $window) {
            # The exit question, as a user meets it from the X. Any problem here is a warning.
            try {
                $windowPattern = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
                $windowPattern.Close()
                Write-Note 'Asked the main window to close'
                $question = Find-AppWindow $process.Id $ExitTitle 10 $window
                if ($null -eq $question) { throw "no window titled '$ExitTitle' appeared" }
                Show-AppWindow $question
                Save-Screenshot '05-exit-question.png'
                try { Save-Tree $question 'tree-5-exit-question.txt' } catch { Add-Warning "Tree dump of the exit question failed: $($_.Exception.Message)" }

                $ae = [System.Windows.Automation.AutomationElement]
                $buttonCondition = New-AndCondition @(
                    (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Button)),
                    (New-PropertyCondition $ae::NameProperty 'Exit'))
                $exitButton = $question.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition)
                if ($null -eq $exitButton) { throw "the exit question has no button named 'Exit'" }
                $exitButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Write-Note 'Pressed Exit'
                if (-not $process.WaitForExit(15000)) { throw 'the app still runs 15 seconds after Exit' }
                Write-Note "The app ended with code $($process.ExitCode) after Exit"
                $portDeadline = (Get-Date).AddSeconds(5)
                while ((Test-PortListening) -and (Get-Date) -lt $portDeadline) { Start-Sleep -Milliseconds 250 }
                if (Test-PortListening) { throw "port $Port still listens after the app ended" }
                Write-Note "Port $Port is free"
            }
            catch {
                Add-Warning "Exit question: $($_.Exception.Message)"
            }
        }
    }
}
catch {
    Add-Failure "The smoke test itself failed: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)"
}
finally {
    # The X asks a question before the app ends, and the exit question check above may not have got through it.
    # Whatever still runs is ended here, which a user never needs to confirm.
    if ($null -ne $process -and -not $process.HasExited) {
        Write-Note 'Ending the app process'
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        $process.WaitForExit(10000) | Out-Null
    }

    $logs = Join-Path $dataFolder 'logs'
    $crashFile = Join-Path $dataFolder 'crash.txt'
    # Each piece is collected on its own, so one that fails does not stop the others.
    if (-not (Test-Path -LiteralPath $dataFolder)) {
        Add-Warning "The app made no data folder at $dataFolder"
    }
    else {
        if (Test-Path -LiteralPath $logs) {
            try { Copy-Item -LiteralPath $logs -Destination $OutDir -Recurse -Force }
            catch { Add-Warning "Copying the logs folder failed: $($_.Exception.Message)" }
        }
        else {
            Add-Warning "The app wrote no logs folder in $dataFolder"
        }
        foreach ($file in 'crash.txt', 'app.json', 'settings.json') {
            $path = Join-Path $dataFolder $file
            if (Test-Path -LiteralPath $path) {
                try { Copy-Item -LiteralPath $path -Destination $OutDir -Force }
                catch { Add-Warning "Copying $file failed: $($_.Exception.Message)" }
            }
        }
        try {
            # The browser profiles hold thousands of small files, so they are listed by total size only.
            $profiles = 'browser', 'preview', 'app-preview'
            $dataListing = @(Get-ChildItem -LiteralPath $dataFolder -Force | Sort-Object Name | ForEach-Object {
                if ($_.PSIsContainer -and $profiles -contains $_.Name) {
                    $size = (Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
                    '{0,10}  {1}\  (browser profile, total)' -f [long]$size, $_.Name
                }
                elseif ($_.PSIsContainer) {
                    Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force | ForEach-Object {
                        '{0,10}  {1}' -f $_.Length, $_.FullName.Substring($dataFolder.Length + 1)
                    }
                }
                else {
                    '{0,10}  {1}' -f $_.Length, $_.Name
                }
            })
            Save-Text 'data-folder.txt' $dataListing
        }
        catch {
            Add-Warning "Listing the data folder failed: $($_.Exception.Message)"
        }
    }

    # A crash that gets past the app's own handlers lands in the Application event log.
    if ($null -ne $started) {
        try {
            $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $started } -ErrorAction SilentlyContinue |
                Where-Object { $_.ProviderName -in '.NET Runtime', 'Application Error', 'Windows Error Reporting' } |
                ForEach-Object { "$($_.TimeCreated.ToString('HH:mm:ss')) $($_.ProviderName) $($_.Id)`n$($_.Message)`n" })
            Save-Text 'events.txt' $(if ($events.Count -gt 0) { $events } else { 'No .NET Runtime, Application Error or Windows Error Reporting events since the start.' })
        }
        catch {
            Add-Warning "Reading the Application event log failed: $($_.Exception.Message)"
        }
    }

    # The crash check reads the app's own files, not the copies, so a failed copy cannot hide a crash. A file it
    # cannot read fails the test for the same reason.
    try {
        $crashSources = New-Object System.Collections.Generic.List[string]
        if (Test-Path -LiteralPath $logs) {
            Get-ChildItem -LiteralPath $logs -Recurse -File | Where-Object { $_.Extension -eq '.log' } |
                ForEach-Object { $crashSources.Add($_.FullName) }
        }
        if (Test-Path -LiteralPath $crashFile) { $crashSources.Add($crashFile) }
        foreach ($source in $crashSources) {
            try {
                foreach ($line in @(Select-String -LiteralPath $source -SimpleMatch 'Unhandled exception')) {
                    Add-Failure "$($line.Filename) line $($line.LineNumber): $($line.Line)"
                }
            }
            catch {
                Add-Failure "Could not read $source to look for unhandled exceptions: $($_.Exception.Message)"
            }
        }
        Write-Note "Looked for unhandled exceptions in $($crashSources.Count) files"
        $unpacked = @($crashSources | Where-Object { $_ -ne $crashFile } |
            ForEach-Object { Select-String -LiteralPath $_ -SimpleMatch 'DLLs: unpacked from the exe into' })
        if ($unpacked.Count -eq 0) { Add-Failure "The app's log has no 'DLLs: unpacked from the exe into' line" }
        else { Write-Note $unpacked[0].Line }
    }
    catch {
        Add-Failure "Could not look for unhandled exceptions in $dataFolder`: $($_.Exception.Message)"
    }

    $summary = New-Object System.Collections.Generic.List[string]
    $summary.Add($(if ($failures.Count -eq 0) { 'Smoke test passed.' } else { 'Smoke test FAILED.' }))
    $summary.Add('')
    $summary.Add("Failures: $($failures.Count)")
    foreach ($item in $failures) { $summary.Add("- $item") }
    $summary.Add("Warnings: $($warnings.Count)")
    foreach ($item in $warnings) { $summary.Add("- $item") }
    Save-Text 'summary.txt' $summary
    if ($env:GITHUB_STEP_SUMMARY) {
        Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value (@('## Smoke test', '') + $summary) -Encoding UTF8
    }
    $http.Dispose()
}

if ($failures.Count -gt 0) { exit 1 }
