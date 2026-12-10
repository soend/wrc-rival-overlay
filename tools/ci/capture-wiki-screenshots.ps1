<#
.SYNOPSIS
Captures wiki screenshots of the standalone WRC rival tower app and the SimHub plugin on a Windows runner.

.DESCRIPTION
Switches Windows to dark mode on a 1920x1080 desktop, runs a local fake RaceNet HTTP server for signed-in states,
drives the standalone app through UI Automation and SimHub through the capture-branch-only in-process WPF
CaptureBridge, crops screenshots to each window's visible DWM frame, and saves element trees with exact bounding
rectangles (.tree.txt and .meta.json) for post-processing and highlight boxes.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$AppExe,
    [Parameter(Mandatory = $true)][string]$SimHubDir,
    [Parameter(Mandatory = $true)][string]$OutDir
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path
$logFile = Join-Path $OutDir 'capture.log'
$warnings = New-Object System.Collections.Generic.List[string]

function Write-Note([string]$text) {
    $line = (Get-Date -Format 'HH:mm:ss.fff') + ' ' + $text
    Write-Host $line
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
}

function Add-Warning([string]$text) {
    $warnings.Add($text)
    Write-Note "WARNING: $text"
    Write-Host "::warning::$text"
}

function Save-Text([string]$name, [string[]]$lines) {
    if ($null -eq $lines -or $lines.Length -eq 0) { $lines = @('(nothing)') }
    Set-Content -LiteralPath (Join-Path $OutDir $name) -Value $lines -Encoding UTF8
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
public struct CAPTURE_RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

public static class CaptureWin
{
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    public const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out CAPTURE_RECT rect);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out CAPTURE_RECT pvAttribute, int cbAttribute);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
}
'@

try { [CaptureWin]::SetProcessDPIAware() | Out-Null } catch { Add-Warning "SetProcessDPIAware failed: $($_.Exception.Message)" }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, System.Net.Http, UIAutomationClient, UIAutomationTypes

$httpClient = New-Object System.Net.Http.HttpClient
$httpClient.Timeout = [TimeSpan]::FromSeconds(15)

function Set-DarkMode {
    $themes = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes'
    $personalize = Join-Path $themes 'Personalize'
    if (-not (Test-Path -LiteralPath $personalize)) { New-Item -Path $personalize -Force | Out-Null }
    Set-ItemProperty -LiteralPath $themes -Name 'CurrentTheme' -Value (Join-Path $env:WINDIR 'resources\Themes\dark.theme') -Type String
    Set-ItemProperty -LiteralPath $personalize -Name 'AppsUseLightTheme' -Value 0 -Type DWord
    Set-ItemProperty -LiteralPath $personalize -Name 'SystemUsesLightTheme' -Value 0 -Type DWord
    Write-Note 'Switched Windows to dark mode'
}

function Get-DwmRect([IntPtr]$hwnd, $fallbackElement = $null) {
    $rect = New-Object CAPTURE_RECT
    if ($hwnd -ne [IntPtr]::Zero) {
        $hr = [CaptureWin]::DwmGetWindowAttribute($hwnd, [CaptureWin]::DWMWA_EXTENDED_FRAME_BOUNDS, [ref]$rect, [System.Runtime.InteropServices.Marshal]::SizeOf($rect))
        if ($hr -eq 0 -and $rect.Right -gt $rect.Left -and $rect.Bottom -gt $rect.Top) {
            return [pscustomobject]@{ x = $rect.Left; y = $rect.Top; w = ($rect.Right - $rect.Left); h = ($rect.Bottom - $rect.Top); source = 'dwm' }
        }
        if ([CaptureWin]::GetWindowRect($hwnd, [ref]$rect) -and $rect.Right -gt $rect.Left -and $rect.Bottom -gt $rect.Top) {
            return [pscustomobject]@{ x = $rect.Left; y = $rect.Top; w = ($rect.Right - $rect.Left); h = ($rect.Bottom - $rect.Top); source = 'win32' }
        }
    }
    if ($null -ne $fallbackElement) {
        $box = $fallbackElement.Current.BoundingRectangle
        if (-not [double]::IsInfinity($box.X) -and $box.Width -gt 0 -and $box.Height -gt 0) {
            return [pscustomobject]@{ x = [int][math]::Round($box.X); y = [int][math]::Round($box.Y); w = [int][math]::Round($box.Width); h = [int][math]::Round($box.Height); source = 'uia' }
        }
    }
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    return [pscustomobject]@{ x = $screen.Left; y = $screen.Top; w = $screen.Width; h = $screen.Height; source = 'screen' }
}

function Get-RawWindowRect([IntPtr]$hwnd) {
    $rect = New-Object CAPTURE_RECT
    if ($hwnd -ne [IntPtr]::Zero -and [CaptureWin]::GetWindowRect($hwnd, [ref]$rect)) {
        return [pscustomobject]@{ x = $rect.Left; y = $rect.Top; w = ($rect.Right - $rect.Left); h = ($rect.Bottom - $rect.Top) }
    }
    return $null
}

function Save-DesktopPng([string]$fileName) {
    try {
        $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bitmap = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.CopyFromScreen($screen.Left, $screen.Top, 0, 0, $bitmap.Size)
            $bitmap.Save((Join-Path $OutDir $fileName), [System.Drawing.Imaging.ImageFormat]::Png)
            Write-Note "Saved desktop $fileName"
        }
        finally {
            $graphics.Dispose()
            $bitmap.Dispose()
        }
    }
    catch {
        Add-Warning "Desktop screenshot $fileName failed: $($_.Exception.Message)"
    }
}

function Save-CroppedPng([string]$fileName, $rect) {
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $x1 = [math]::Max($screen.Left, [int]$rect.x)
    $y1 = [math]::Max($screen.Top, [int]$rect.y)
    $x2 = [math]::Min($screen.Right, [int]($rect.x + $rect.w))
    $y2 = [math]::Min($screen.Bottom, [int]($rect.y + $rect.h))
    $w = $x2 - $x1
    $h = $y2 - $y1
    if ($w -le 0 -or $h -le 0) {
        Add-Warning "Cannot crop $fileName`: empty rect"
        return $null
    }
    $bitmap = New-Object System.Drawing.Bitmap $w, $h
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($x1, $y1, 0, 0, $bitmap.Size)
        $bitmap.Save((Join-Path $OutDir $fileName), [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Note "Saved $fileName ($($w)x$($h) from $($rect.source) at $x1,$y1)"
        return [pscustomobject]@{ x = $x1; y = $y1; w = $w; h = $h; source = $rect.source }
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Show-WindowFront($element) {
    try {
        $handle = [IntPtr]$element.Current.NativeWindowHandle
        if ($handle -eq [IntPtr]::Zero) { return }
        if ([CaptureWin]::IsIconic($handle)) { [CaptureWin]::ShowWindow($handle, 9) | Out-Null }
        if ([CaptureWin]::GetForegroundWindow() -eq $handle) { return }
        [CaptureWin]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
        [CaptureWin]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
        [CaptureWin]::SetForegroundWindow($handle) | Out-Null
        Start-Sleep -Milliseconds 500
    }
    catch {
        Add-Warning "Show-WindowFront failed: $($_.Exception.Message)"
    }
}

function Move-WindowSafe($element, [int]$x, [int]$y, [int]$w, [int]$h) {
    try {
        $handle = [IntPtr]$element.Current.NativeWindowHandle
        if ($handle -eq [IntPtr]::Zero) { return }
        [CaptureWin]::ShowWindow($handle, 9) | Out-Null
        Start-Sleep -Milliseconds 250
        [CaptureWin]::MoveWindow($handle, $x, $y, $w, $h, $true) | Out-Null
        Start-Sleep -Milliseconds 500
    }
    catch {
        Add-Warning "Move-WindowSafe failed: $($_.Exception.Message)"
    }
}

function Move-CursorAway {
    [CaptureWin]::SetCursorPos(1915, 5) | Out-Null
}

function Click-ScreenPoint([int]$x, [int]$y, [switch]$RightClick) {
    [CaptureWin]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 150
    if ($RightClick) {
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    else {
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    Start-Sleep -Milliseconds 300
}

function Get-SafeRect($box) {
    try {
        if ($null -eq $box) { return $null }
        if ([double]::IsInfinity($box.X) -or [double]::IsInfinity($box.Y) -or [double]::IsInfinity($box.Width) -or [double]::IsInfinity($box.Height)) { return $null }
        if ([double]::IsNaN($box.X) -or [double]::IsNaN($box.Y) -or [double]::IsNaN($box.Width) -or [double]::IsNaN($box.Height)) { return $null }
        if ($box.Width -le 0 -or $box.Height -le 0) { return $null }
        return [pscustomobject]@{
            x = [int][math]::Round($box.X)
            y = [int][math]::Round($box.Y)
            w = [int][math]::Round($box.Width)
            h = [int][math]::Round($box.Height)
        }
    }
    catch {
        return $null
    }
}

function Click-ElementCenter($element, [switch]$RightClick) {
    $box = Get-SafeRect $element.Current.BoundingRectangle
    if ($null -eq $box) { throw "Element '$($element.Current.Name)' has empty bounding rectangle" }
    Click-ScreenPoint ([int]($box.x + $box.w / 2)) ([int]($box.y + $box.h / 2)) -RightClick:$RightClick
}

function Capture-Screen {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)]$Window,
        $CropWindow = $null,
        [int]$TreeSeconds = 25
    )

    Show-WindowFront $Window
    Move-CursorAway
    Start-Sleep -Milliseconds 400

    $cropTarget = if ($null -ne $CropWindow) { $CropWindow } else { $Window }
    $cropHwnd = [IntPtr]$cropTarget.Current.NativeWindowHandle
    $cropRect = Get-DwmRect $cropHwnd $cropTarget
    $savedRect = Save-CroppedPng "$Name.png" $cropRect
    if ($null -eq $savedRect) { $savedRect = $cropRect }

    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $textLines = New-Object System.Collections.Generic.List[string]
    $elements = New-Object System.Collections.Generic.List[object]
    $limit = 3500
    $deadline = (Get-Date).AddSeconds($TreeSeconds)
    $stack = New-Object System.Collections.Generic.Stack[object]
    $stack.Push(@($Window, 0))

    while ($stack.Count -gt 0 -and $textLines.Count -lt $limit) {
        if ((Get-Date) -gt $deadline) { break }
        $item = $stack.Pop()
        $el = $item[0]
        $depth = $item[1]
        try {
            $cur = $el.Current
            $ct = $cur.ControlType.ProgrammaticName
            $elName = ([string]$cur.Name) -replace "`r", '\r' -replace "`n", '\n'
            $elId = [string]$cur.AutomationId
            $elClass = [string]$cur.ClassName
            $r = Get-SafeRect $cur.BoundingRectangle
            $rel = $null
            if ($null -ne $r) {
                $rel = [pscustomobject]@{ x = $r.x - $savedRect.x; y = $r.y - $savedRect.y; w = $r.w; h = $r.h }
            }
            $relStr = if ($null -ne $rel) { "[$($rel.x),$($rel.y),$($rel.w),$($rel.h)]" } else { '[empty]' }
            $textLines.Add(('  ' * $depth) + "$ct name='$elName' id='$elId' class='$elClass' rel=$relStr enabled=$($cur.IsEnabled) offscreen=$($cur.IsOffscreen)")
            $elements.Add([pscustomobject]@{
                depth = $depth; controlType = $ct; name = $elName; automationId = $elId; className = $elClass
                isEnabled = $cur.IsEnabled; isOffscreen = $cur.IsOffscreen; rect = $r; rel = $rel
            })
            if ($depth -ge 35 -or $ct -eq 'ControlType.Document' -or $elClass -eq 'Chrome_RenderWidgetHostHWND') { continue }
            $children = New-Object System.Collections.Generic.List[object]
            $child = $walker.GetFirstChild($el)
            while ($null -ne $child -and ($textLines.Count + $children.Count) -lt $limit) {
                if ((Get-Date) -gt $deadline) { break }
                $children.Add($child)
                $child = $walker.GetNextSibling($child)
            }
            for ($i = $children.Count - 1; $i -ge 0; $i--) { $stack.Push(@($children[$i], ($depth + 1))) }
        }
        catch {}
    }
    Save-Text "$Name.tree.txt" $textLines
    $meta = [pscustomobject]@{
        name = $Name; imageWidth = $savedRect.w; imageHeight = $savedRect.h; cropRect = $savedRect
        windowRect = (Get-RawWindowRect $cropHwnd); elementCount = $elements.Count; elements = $elements
    }
    $meta | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutDir "$Name.meta.json") -Encoding UTF8
    Write-Note "Saved $Name.tree.txt and $Name.meta.json ($($elements.Count) elements)"
}

function New-PropertyCondition($property, $value) {
    New-Object System.Windows.Automation.PropertyCondition($property, $value)
}

function New-AndCondition([object[]]$conditions) {
    [System.Windows.Automation.AndCondition]::new([System.Windows.Automation.Condition[]]$conditions)
}

function Get-ProcessWindows([int]$processId) {
    $ae = [System.Windows.Automation.AutomationElement]
    $result = New-Object System.Collections.Generic.List[object]
    $cond = New-AndCondition @(
        (New-PropertyCondition $ae::ProcessIdProperty $processId),
        (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Window)))
    $top = $ae::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    for ($i = 0; $i -lt $top.Count; $i++) {
        $w = $top.Item($i)
        $result.Add($w)
        try {
            $owned = $w.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
            for ($j = 0; $j -lt $owned.Count; $j++) { $result.Add($owned.Item($j)) }
        }
        catch {}
    }
    return $result
}

function Find-WindowByName([int]$processId, [string]$name, [int]$seconds, $owner = $null) {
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
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Find-ByName($root, [string]$name, $controlType = $null) {
    $ae = [System.Windows.Automation.AutomationElement]
    $cond = if ($null -ne $controlType) {
        New-AndCondition @(
            (New-PropertyCondition $ae::ControlTypeProperty $controlType),
            (New-PropertyCondition $ae::NameProperty $name))
    }
    else {
        New-PropertyCondition $ae::NameProperty $name
    }
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Invoke-UiElement($element) {
    $pat = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) {
        $pat.Invoke()
        return 'InvokePattern'
    }
    if ($element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) {
        $pat.Select()
        return 'SelectionItemPattern'
    }
    Click-ElementCenter $element
    return 'MouseClick'
}

# Fake local RaceNet HTTP server on 18888.
$fakeRaceNetPort = 18888
$fakeRaceNetUrl = "http://127.0.0.1:$fakeRaceNetPort/api/"
$fakeRaceNetLog = [System.Collections.Concurrent.ConcurrentQueue[string]]::new()
$fakeServerState = @{ Runspace = $null; PowerShell = $null; Handle = $null; Listener = $null }

function Start-FakeRaceNetServer {
    $listener = New-Object System.Net.HttpListener
    $listener.Prefixes.Add($fakeRaceNetUrl)
    $listener.Start()
    $rs = [RunspaceFactory]::CreateRunspace()
    $rs.Open()
    $ps = [PowerShell]::Create()
    $ps.Runspace = $rs
    $null = $ps.AddScript({
        param($listener, $logQueue)
        while ($listener.IsListening) {
            try { $ctx = $listener.GetContext() } catch { break }
            try {
                $req = $ctx.Request
                $res = $ctx.Response
                $path = $req.Url.AbsolutePath
                $method = $req.HttpMethod
                $status = 200
                $body = '{}'

                if ($method -eq 'POST' -and $path -eq '/api/identity/refresh-auth') {
                    $body = '{"access_token":"fake-access-token","refresh_token":"fake-refresh-token","expires_in":14400}'
                }
                elseif ($method -eq 'POST' -and $path -eq '/api/identity/logout') {
                    $body = '{}'
                }
                elseif ($method -eq 'GET' -and $path -eq '/api/identity/secured') {
                    $body = '{"displayName":"Driver"}'
                }
                elseif ($method -eq 'GET' -and $path -like '/api/wrc2023clubs/memberships/active*') {
                    $body = '{"activeMemberships":[{"clubID":"1001","clubName":"Example Rally Club","currentChampionshipSummary":{"isActiveNow":true}},{"clubID":"1002","clubName":"Weekend Gravel Club","currentChampionshipSummary":{"isActiveNow":true}},{"clubID":"1003","clubName":"Tarmac Sprint Club","currentChampionshipSummary":{"isActiveNow":false}}]}'
                }
                else {
                    $status = 404
                    $body = '{}'
                }

                $logQueue.Enqueue("$(Get-Date -Format 'HH:mm:ss.fff') $method $($req.Url.PathAndQuery) -> $status")
                $res.StatusCode = $status
                $res.ContentType = 'application/json; charset=utf-8'
                $bytes = [System.Text.Encoding]::UTF8.GetBytes($body)
                $res.ContentLength64 = $bytes.Length
                $res.OutputStream.Write($bytes, 0, $bytes.Length)
                $res.OutputStream.Close()
            }
            catch {
                $logQueue.Enqueue("$(Get-Date -Format 'HH:mm:ss.fff') ERROR: $($_.Exception.Message)")
            }
        }
    }).AddArgument($listener).AddArgument($fakeRaceNetLog)
    $handle = $ps.BeginInvoke()
    $fakeServerState.Runspace = $rs
    $fakeServerState.PowerShell = $ps
    $fakeServerState.Handle = $handle
    $fakeServerState.Listener = $listener
    Write-Note "Started fake RaceNet server at $fakeRaceNetUrl"
}

function Stop-FakeRaceNetServer {
    try {
        if ($null -ne $fakeServerState.Listener) { $fakeServerState.Listener.Stop(); $fakeServerState.Listener.Close() }
        if ($null -ne $fakeServerState.PowerShell) { $fakeServerState.PowerShell.Stop(); $fakeServerState.PowerShell.Dispose() }
        if ($null -ne $fakeServerState.Runspace) { $fakeServerState.Runspace.Close(); $fakeServerState.Runspace.Dispose() }
    }
    catch {}
    $lines = New-Object System.Collections.Generic.List[string]
    $entry = $null
    while ($fakeRaceNetLog.TryDequeue([ref]$entry)) { $lines.Add($entry) }
    Save-Text 'fake-racenet.log' $lines
}

$dataFolder = Join-Path $env:LOCALAPPDATA 'WrcRivalOverlay'
$wrcTelemetryFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\WRC\telemetry'
$bridgeUrl = 'http://127.0.0.1:18889'

function Write-FakeSignIn {
    New-Item -ItemType Directory -Force $dataFolder | Out-Null
    $signInPath = Join-Path $dataFolder 'signin.dat'
    $markerPath = Join-Path $dataFolder 'capture-racenet-url.txt'
    Set-Content -LiteralPath $markerPath -Value $fakeRaceNetUrl -Encoding UTF8 -NoNewline

    $escapedPath = $signInPath.Replace("'", "''")
    $script = @"
Add-Type -AssemblyName System.Security
`$json = '{"version":1,"refreshToken":"fake-refresh-token","savedAt":"2026-12-10T10:00:00.0000000Z"}'
`$plain = [System.Text.Encoding]::UTF8.GetBytes(`$json)
`$entropy = [System.Text.Encoding]::UTF8.GetBytes('WrcRivalOverlay sign-in 1')
`$enc = [System.Security.Cryptography.ProtectedData]::Protect(`$plain, `$entropy, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
[System.IO.File]::WriteAllBytes('$escapedPath', `$enc)
"@
    $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($script))
    & powershell.exe -NoProfile -NonInteractive -EncodedCommand $encoded
    if ($LASTEXITCODE -ne 0) { throw "Writing DPAPI signin.dat failed with exit code $LASTEXITCODE" }
    Write-Note "Wrote fake DPAPI signin.dat"
}

function Clear-FakeSignIn {
    foreach ($f in 'signin.dat', 'capture-racenet-url.txt') {
        $p = Join-Path $dataFolder $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
    }
}

function Enable-CaptureBridgeMarker {
    New-Item -ItemType Directory -Force $dataFolder | Out-Null
    Set-Content -LiteralPath (Join-Path $dataFolder 'capture-bridge.txt') -Value "$bridgeUrl/" -Encoding UTF8 -NoNewline
}

function Reset-WrcTelemetryFolder([bool]$createEmptyConfig) {
    if (Test-Path -LiteralPath $wrcTelemetryFolder) {
        Remove-Item -LiteralPath $wrcTelemetryFolder -Recurse -Force
    }
    if ($createEmptyConfig) {
        New-Item -ItemType Directory -Force (Join-Path $wrcTelemetryFolder 'udp') | Out-Null
        $cfg = "{`r`n  `"schema`": 2,`r`n  `"udp`": {`r`n    `"packets`": []`r`n  }`r`n}`r`n"
        [System.IO.File]::WriteAllText((Join-Path $wrcTelemetryFolder 'config.json'), $cfg, (New-Object System.Text.UTF8Encoding $false))
        Write-Note "Created empty WRC telemetry config at $wrcTelemetryFolder"
    }
}

function Wait-PortFree([int]$port, [int]$seconds = 10) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $conn = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
        if ($null -eq $conn) { return $true }
        Start-Sleep -Milliseconds 300
    }
    return $false
}

function Stop-ProcessCleanly($proc, [string]$name) {
    if ($null -eq $proc -or $proc.HasExited) { return }
    Write-Note "Stopping $name (pid $($proc.Id))"
    try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
    $proc.WaitForExit(10000) | Out-Null
}

function Capture-StandaloneAppRemaining {
    Write-Note '=== PHASE 1: Standalone app (3 remaining fixes: Appearance look, Appearance standings, Dashboard test tower) ==='
    if (Test-Path -LiteralPath $dataFolder) { Remove-Item -LiteralPath $dataFolder -Recurse -Force }
    Write-FakeSignIn
    Reset-WrcTelemetryFolder $true

    $proc = Start-Process -FilePath $AppExe -WorkingDirectory (Split-Path -Parent $AppExe) -PassThru
    $null = $proc.Handle
    try {
        $window = Find-WindowByName $proc.Id 'WRC rival tower' 30
        if ($null -eq $window) { throw 'Standalone app window did not appear' }
        Move-WindowSafe $window 120 80 1080 720
        Start-Sleep -Seconds 5

        # Switch telemetry on so status row is ready
        $switchBtn = Find-ByName $window 'Switch telemetry on' ([System.Windows.Automation.ControlType]::Button)
        if ($null -ne $switchBtn) {
            Invoke-UiElement $switchBtn | Out-Null
            Start-Sleep -Seconds 2
        }

        # Click Show test tower with real mouse click so Click="TestTower_Click" fires!
        $testToggle = Find-ByName $window 'Show test tower'
        if ($null -ne $testToggle) {
            Show-WindowFront $window
            Click-ElementCenter $testToggle
            Write-Note 'Mouse-clicked Show test tower; waiting 9s for mid-stage split...'
            Start-Sleep -Seconds 9
            Capture-Screen -Name 'app-09-dashboard-address-test-tower' -Window $window
            Click-ElementCenter $testToggle
            Start-Sleep -Seconds 1
        }
        else {
            Add-Warning 'Show test tower toggle not found'
        }

        # Appearance tab -> scroll the left ScrollViewer (ClassName == ScrollViewer) to 45.5% for Place and size + Colours
        $tabApp = Find-ByName $window 'Appearance' ([System.Windows.Automation.ControlType]::TabItem)
        if ($null -ne $tabApp) {
            Invoke-UiElement $tabApp | Out-Null
            Start-Sleep -Seconds 4

            $ae = [System.Windows.Automation.AutomationElement]
            $sv = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-PropertyCondition $ae::ClassNameProperty 'ScrollViewer'))
            if ($null -ne $sv) {
                $sp = $sv.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 45.5)
                Start-Sleep -Milliseconds 800
                Capture-Screen -Name 'app-03b-appearance-look' -Window $window
                $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0.0)
                Start-Sleep -Milliseconds 500
            }
            else {
                Add-Warning 'Left ScrollViewer not found on Appearance tab'
            }

            # Click "Picture shows Rally standings" RadioButton via mouse click
            $standingsBtn = Find-ByName $window 'Picture shows Rally standings' ([System.Windows.Automation.ControlType]::RadioButton)
            if ($null -ne $standingsBtn) {
                Show-WindowFront $window
                Click-ElementCenter $standingsBtn
                Start-Sleep -Seconds 2
                Capture-Screen -Name 'app-04-appearance-standings' -Window $window
            }
            else {
                Add-Warning 'Picture shows Rally standings RadioButton not found'
            }
        }
    }
    finally {
        Stop-ProcessCleanly $proc 'WrcRivalOverlay.exe'
        Wait-PortFree 8889 10 | Out-Null
    }
}

# --- CaptureBridge helpers for SimHub ---
function Invoke-Bridge([string]$pathAndQuery) {
    $resp = $httpClient.GetAsync("$bridgeUrl$pathAndQuery").GetAwaiter().GetResult()
    $txt = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $resp.IsSuccessStatusCode) { throw "Bridge $pathAndQuery failed: $($resp.StatusCode) $txt" }
    return ($txt | ConvertFrom-Json)
}

function Wait-Bridge([int]$seconds = 25) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $r = Invoke-Bridge '/ping'
            if ($r.ok) {
                Write-Note 'CaptureBridge is ready!'
                return $true
            }
        }
        catch {}
        Start-Sleep -Milliseconds 600
    }
    return $false
}

function Capture-SimHubScreen {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)]$MainWindow,
        $CropRectOverride = $null,
        [string]$TitleContains = ''
    )

    Show-WindowFront $MainWindow
    Move-CursorAway
    Start-Sleep -Milliseconds 500

    $cropRect = if ($null -ne $CropRectOverride) {
        $CropRectOverride
    }
    else {
        $hwnd = [IntPtr]$MainWindow.Current.NativeWindowHandle
        Get-DwmRect $hwnd $MainWindow
    }
    $savedRect = Save-CroppedPng "$Name.png" $cropRect
    if ($null -eq $savedRect) { $savedRect = $cropRect }

    $q = if ($TitleContains) { "/tree?titleContains=$([Uri]::EscapeDataString($TitleContains))" } else { '/tree' }
    $tree = Invoke-Bridge $q
    $textLines = New-Object System.Collections.Generic.List[string]
    $elements = New-Object System.Collections.Generic.List[object]

    foreach ($el in @($tree.elements)) {
        $r = $el.rect
        if ($null -eq $r) { continue }
        $rel = [pscustomobject]@{
            x = [int]$r.x - $savedRect.x
            y = [int]$r.y - $savedRect.y
            w = [int]$r.w
            h = [int]$r.h
        }
        $elName = ([string]$el.name) -replace "`r", '\r' -replace "`n", '\n'
        $textLines.Add(('  ' * [int]$el.depth) + "$($el.controlType) name='$elName' id='$($el.automationId)' rel=[$($rel.x),$($rel.y),$($rel.w),$($rel.h)] enabled=$($el.isEnabled)")
        $elements.Add([pscustomobject]@{
            depth = [int]$el.depth
            controlType = [string]$el.controlType
            name = $elName
            automationId = [string]$el.automationId
            className = [string]$el.className
            isEnabled = [bool]$el.isEnabled
            isOffscreen = $false
            rect = [pscustomobject]@{ x = [int]$r.x; y = [int]$r.y; w = [int]$r.w; h = [int]$r.h }
            rel = $rel
        })
    }

    Save-Text "$Name.tree.txt" $textLines
    $meta = [pscustomobject]@{
        name = $Name
        imageWidth = $savedRect.w
        imageHeight = $savedRect.h
        cropRect = $savedRect
        windows = $tree.windows
        elementCount = $elements.Count
        elements = $elements
    }
    $meta | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutDir "$Name.meta.json") -Encoding UTF8
    Write-Note "Saved SimHub $Name.tree.txt and $Name.meta.json ($($elements.Count) elements)"
    return $tree
}

function Find-BridgeElement {
    param(
        [Parameter(Mandatory = $true)]$Tree,
        [string]$Exact = '',
        [string]$Contains = '',
        [string]$ClassName = '',
        [string]$ClassLike = '',
        [string]$AutomationId = '',
        [int]$MaxX = 99999,
        [int]$MinX = -99999,
        [int]$MinY = -99999,
        [int]$MaxY = 99999
    )
    $candidates = New-Object System.Collections.Generic.List[object]
    foreach ($el in @($Tree.elements)) {
        if (-not $el.isEnabled -or $null -eq $el.rect) { continue }
        $r = $el.rect
        if ($r.w -le 4 -or $r.h -le 4) { continue }
        if ($r.x -gt $MaxX -or $r.x -lt $MinX -or $r.y -lt $MinY -or $r.y -gt $MaxY) { continue }
        if ($ClassName -and ($el.className -ne $ClassName)) { continue }
        if ($ClassLike -and ($el.className -notlike $ClassLike)) { continue }
        if ($AutomationId -and ($el.automationId -ne $AutomationId)) { continue }
        $n = [string]$el.name
        if ($Exact -and (-not $n.Equals($Exact, [System.StringComparison]::OrdinalIgnoreCase))) { continue }
        if ($Contains -and ($n.IndexOf($Contains, [System.StringComparison]::OrdinalIgnoreCase) -lt 0)) { continue }
        $candidates.Add($el)
    }
    if ($candidates.Count -eq 0) { return $null }
    $interactive = @($candidates | Where-Object { $_.className -match 'Button|Item|Tab|Expander|Toggle|CheckBox|RadioButton|ComboBox|TextBox' })
    if ($interactive.Count -gt 0) { return $interactive[0] }
    return $candidates[0]
}

function Click-BridgeElement($el, [string]$label) {
    $r = $el.rect
    $cx = [int]($r.x + $r.w / 2)
    $cy = [int]($r.y + $r.h / 2)
    Write-Note "Clicking SimHub '$label' ($($el.className) '$($el.name)') at ($cx, $cy)"
    Click-ScreenPoint $cx $cy
}

function Get-SimHubMainWindow([int]$processId) {
    $wins = Get-ProcessWindows $processId
    $best = $null
    $bestArea = 0
    foreach ($w in $wins) {
        try {
            $r = Get-SafeRect $w.Current.BoundingRectangle
            if ($null -eq $r) { continue }
            $area = $r.w * $r.h
            if ($area -gt $bestArea -and $r.w -ge 700 -and $r.h -ge 500) {
                $best = $w; $bestArea = $area
            }
        }
        catch {}
    }
    return $best
}

function Get-SimHubChildDialogs([int]$processId, $mainWin) {
    $wins = Get-ProcessWindows $processId
    $dlgs = New-Object System.Collections.Generic.List[object]
    foreach ($w in $wins) {
        try {
            if ($null -ne $mainWin -and [System.Windows.Automation.Automation]::Compare($w, $mainWin)) { continue }
            $r = Get-SafeRect $w.Current.BoundingRectangle
            if ($null -ne $r -and $r.w -ge 200 -and $r.h -ge 150) {
                $dlgs.Add([pscustomobject]@{ element = $w; rect = $r })
            }
        }
        catch {}
    }
    return $dlgs
}

function Seed-SimHubPluginActivation {
    $pluginsDataDir = Join-Path $SimHubDir 'PluginsData'
    New-Item -ItemType Directory -Force $pluginsDataDir | Out-Null
    $actPath = Join-Path $pluginsDataDir 'PluginsActivation.json'
    $json = @'
[
  {"ClassName":"Simhub.Plugins.SimuLight.SimuLightPlugin","IsEnabled":false,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.OutputPlugins.Dash.SerialDashPlugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.AudioControl.AudioControlPlugin","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.OutputPlugins.BeltTensionner.BeltTensionnerPlugin","IsEnabled":false,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.OutputPlugins.ControlRemapper.ControlMapperPlugin","IsEnabled":false,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.InputPlugins.JoystickPlugin","IsEnabled":true,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.OutputPlugins.SerialComm.CustomSerialPlugin","IsEnabled":false,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.OutputPlugins.GraphicalDash.GraphicalDashPlugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.Devices.DevicesPlugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.Gmail.GmailPlugin","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.Logitech.HeadsetInfo","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.KeyboardEmulator.KeyboardEmulatorPlugin","IsEnabled":true,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.InputPlugins.KeyboardReaderPlugin","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.InputPlugins.MIDI.MidiPlugin","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.OutputPlugins.Nextion.NextionPlugin","IsEnabled":false,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.SerialPortMonitor.SerialPortMonitorPlugin","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.ShakeItV3.ShakeITBSV3Plugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.ShakeItV3.ShakeITMotorsV3Plugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.ShakeItWind.ShakeItWindPlugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.PersistantTracker.LapHitoryPlugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.Thrustmaster.ThrustmastersPlugin","IsEnabled":false,"ShowInMainMenu":false,"ShowInMainMenuPosition":0},
  {"ClassName":"SimHub.Plugins.DataPlugins.UDPRelay.UDPRelayPlugin","IsEnabled":false,"ShowInMainMenu":true,"ShowInMainMenuPosition":0},
  {"ClassName":"WrcRivalOverlay.Plugin.RivalTowerPlugin","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0}
]
'@
    Set-Content -LiteralPath $actPath -Value $json -Encoding UTF8
    Write-Note "Seeded $actPath with RivalTowerPlugin enabled"
}

function Dismiss-SimHubStartupWizards([int]$processId, $mainWin) {
    Write-Note 'Dismissing any SimHub startup wizard dialogs...'
    for ($round = 1; $round -le 6; $round++) {
        Start-Sleep -Seconds 2
        $dlgs = @(Get-SimHubChildDialogs $processId $mainWin)
        if ($dlgs.Count -eq 0) {
            Write-Note "No SimHub child dialogs remaining (round $round)"
            break
        }
        $d = $dlgs[0]
        Write-Note "Round $round`: found child dialog $($d.rect.w)x$($d.rect.h) at ($($d.rect.x),$($d.rect.y))"
        Save-CroppedPng "simhub-diag-wizard-$round.png" (Get-DwmRect ([IntPtr]$mainWin.Current.NativeWindowHandle) $mainWin) | Out-Null

        # Try clicking Ok via CaptureBridge if up, else bottom-right Ok button
        $clicked = $false
        try {
            $tree = Invoke-Bridge '/tree'
            $okEl = Find-BridgeElement -Tree $tree -Exact 'Ok' -MinX $d.rect.x -MaxX ($d.rect.x + $d.rect.w) -MinY $d.rect.y -MaxY ($d.rect.y + $d.rect.h)
            if ($null -ne $okEl) {
                Show-WindowFront $d.element
                Click-BridgeElement $okEl "Wizard Ok #$round"
                $clicked = $true
            }
        }
        catch {}

        if (-not $clicked) {
            $okX = $d.rect.x + $d.rect.w - 75
            $okY = $d.rect.y + $d.rect.h - 40
            Write-Note "Clicking fallback Ok on wizard #$round at ($okX, $okY)"
            Show-WindowFront $d.element
            Click-ScreenPoint $okX $okY
        }
    }
}

function Start-SimHubReady([bool]$firstLaunch) {
    if ($firstLaunch) {
        Seed-SimHubPluginActivation
    }
    $simHubExe = Join-Path $SimHubDir 'SimHubWPF.exe'
    $proc = Start-Process -FilePath $simHubExe -WorkingDirectory $SimHubDir -PassThru
    $null = $proc.Handle

    $deadline = (Get-Date).AddSeconds(60)
    $mainWin = $null
    while ((Get-Date) -lt $deadline) {
        $mainWin = Get-SimHubMainWindow $proc.Id
        if ($null -ne $mainWin) { break }
        Start-Sleep -Seconds 1
    }
    if ($null -eq $mainWin) { throw 'SimHub main window did not appear' }
    Start-Sleep -Seconds 4
    Move-WindowSafe $mainWin 100 50 1400 920
    Start-Sleep -Seconds 2

    if (-not (Wait-Bridge 30)) {
        Save-CroppedPng 'simhub-diag-no-bridge.png' (Get-DwmRect ([IntPtr]$mainWin.Current.NativeWindowHandle) $mainWin) | Out-Null
        throw 'CaptureBridge did not respond on http://127.0.0.1:18889/ping'
    }

    Dismiss-SimHubStartupWizards $proc.Id $mainWin

    $mainWin = Get-SimHubMainWindow $proc.Id
    Move-WindowSafe $mainWin 100 50 1400 920
    Start-Sleep -Seconds 1
    return [pscustomobject]@{ Process = $proc; MainWindow = $mainWin }
}

function Capture-SimHubAll {
    Enable-CaptureBridgeMarker
    Reset-WrcTelemetryFolder $true
    Clear-FakeSignIn
    $settingsFile = Join-Path $dataFolder 'settings.json'
    if (Test-Path -LiteralPath $settingsFile) { Remove-Item -LiteralPath $settingsFile -Force }

    Write-Note '=== PHASE 2: SimHub Pass 1 (Signed out + EA WRC + Game config + Plugin sections + Preview) ==='
    $sh = $null
    try {
        $sh = Start-SimHubReady $true
        $proc = $sh.Process
        $mainWin = $sh.MainWindow

        $tree = Capture-SimHubScreen -Name 'simhub-01-home-initial' -MainWindow $mainWin

        # Switch active game to EA WRC
        $changeGame = Find-BridgeElement -Tree $tree -Contains 'Change active game' -MaxY 300
        if ($null -ne $changeGame) {
            Click-BridgeElement $changeGame 'Change active game'
            Start-Sleep -Seconds 2
            $tree = Capture-SimHubScreen -Name 'simhub-02-game-picker' -MainWindow $mainWin

            # Find DelayedSearchTextBox (id='search1') in Available games dialog and type "EA WRC"
            $searchBox = Find-BridgeElement -Tree $tree -AutomationId 'search1'
            if ($null -eq $searchBox) { $searchBox = Find-BridgeElement -Tree $tree -ClassLike '*TextBox*' -MinX 350 -MaxY 250 }
            if ($null -ne $searchBox) {
                Click-BridgeElement $searchBox 'Game search box'
                Start-Sleep -Milliseconds 300
                [System.Windows.Forms.SendKeys]::SendWait('EA WRC')
                Start-Sleep -Seconds 3
                $tree = Capture-SimHubScreen -Name 'simhub-02b-game-picker-filtered' -MainWindow $mainWin
            }

            $eaWrc = Find-BridgeElement -Tree $tree -Exact 'EA WRC' -MinX 450 -MaxX 1100 -MinY 100 -MaxY 850
            if ($null -eq $eaWrc) { $eaWrc = Find-BridgeElement -Tree $tree -Contains 'EA WRC' -MinX 450 -MaxX 1100 -MinY 100 -MaxY 850 }
            if ($null -ne $eaWrc) {
                Click-BridgeElement $eaWrc 'EA WRC'
                Start-Sleep -Seconds 1
                # Click Ok on Available games dialog if still open
                $treeAfterSel = Invoke-Bridge '/tree'
                $okBtn = Find-BridgeElement -Tree $treeAfterSel -Exact 'Ok' -ClassLike '*Button*' -MinX 450 -MaxX 1100 -MinY 800
                if ($null -ne $okBtn) {
                    Click-BridgeElement $okBtn 'Available games Ok'
                }
                Write-Note 'Selected EA WRC; waiting 6s for SimHub to switch active game...'
                Start-Sleep -Seconds 6
                $tree = Capture-SimHubScreen -Name 'simhub-03-home-eawrc' -MainWindow $mainWin
            }
            else {
                Add-Warning 'Could not find visible EA WRC in SimHub game picker'
                $cancelBtn = Find-BridgeElement -Tree $tree -Exact 'Cancel' -ClassLike '*Button*' -MinY 800
                if ($null -ne $cancelBtn) { Click-BridgeElement $cancelBtn 'Cancel game picker'; Start-Sleep -Seconds 1 }
            }
        }
        else {
            Add-Warning 'Could not find Change active game in SimHub Home'
        }

        # Open Game config.
        $gameCfg = Find-BridgeElement -Tree $tree -Contains 'Game config' -MaxY 350
        if ($null -ne $gameCfg) {
            Click-BridgeElement $gameCfg 'Game config.'
            Start-Sleep -Seconds 3
            $tree = Capture-SimHubScreen -Name 'simhub-04-game-config-before' -MainWindow $mainWin

            # Switch to Telemetry tab if present
            $telTab = Find-BridgeElement -Tree $tree -Exact 'Telemetry' -MinX 250 -MaxY 700
            if ($null -ne $telTab) {
                Click-BridgeElement $telTab 'Telemetry tab'
                Start-Sleep -Seconds 1
                $tree = Invoke-Bridge '/tree'
            }

            # Check if Game is properly configured, otherwise click a Configure / Fix button
            $alreadyConfigured = Find-BridgeElement -Tree $tree -Contains 'Game is properly configured' -MaxY 900
            if ($null -eq $alreadyConfigured) {
                $fixBtn = Find-BridgeElement -Tree $tree -Contains 'Configure now' -ClassLike '*Button*' -MaxY 900
                if ($null -eq $fixBtn) { $fixBtn = Find-BridgeElement -Tree $tree -Contains 'Configure game' -ClassLike '*Button*' -MaxY 900 }
                if ($null -eq $fixBtn) { $fixBtn = Find-BridgeElement -Tree $tree -Contains 'Configure' -ClassLike '*Button*' -MinX 300 -MinY 200 -MaxY 900 }
                if ($null -eq $fixBtn) { $fixBtn = Find-BridgeElement -Tree $tree -Contains 'Fix' -ClassLike '*Button*' -MinX 300 -MinY 200 -MaxY 900 }
                if ($null -ne $fixBtn) {
                    Click-BridgeElement $fixBtn 'Configure game'
                    Start-Sleep -Seconds 3
                }
            }
            $tree = Capture-SimHubScreen -Name 'simhub-04b-game-config' -MainWindow $mainWin

            # Capture child dialog cropped on its own if Game config is a separate Window
            $childWin = @($tree.windows | Where-Object {
                $_.isVisible -and $_.PSObject.Properties['rect'] -and $null -ne $_.rect -and $_.rect.w -lt 1350 -and $_.rect.w -gt 350
            }) | Select-Object -First 1
            if ($null -ne $childWin) {
                $r = [pscustomobject]@{ x = [int]$childWin.rect.x; y = [int]$childWin.rect.y; w = [int]$childWin.rect.w; h = [int]$childWin.rect.h; source = 'wpf' }
                Capture-SimHubScreen -Name 'simhub-04c-game-config-dialog' -MainWindow $mainWin -CropRectOverride $r | Out-Null
            }

            # Close Game config dialog if separate, else click Home
            $closeBtn = Find-BridgeElement -Tree $tree -Exact 'Close' -ClassLike '*Button*' -MinX 300 -MaxY 950
            if ($null -eq $closeBtn) { $closeBtn = Find-BridgeElement -Tree $tree -Exact 'Ok' -ClassLike '*Button*' -MinX 300 -MaxY 950 }
            if ($null -ne $closeBtn) { Click-BridgeElement $closeBtn 'Close Game config'; Start-Sleep -Seconds 1 }
            $tree = Invoke-Bridge '/tree'
            $homeBtn = Find-BridgeElement -Tree $tree -Exact 'Home' -MaxX 320 -MaxY 300
            if ($null -ne $homeBtn) { Click-BridgeElement $homeBtn 'Home'; Start-Sleep -Seconds 2 }
            $tree = Capture-SimHubScreen -Name 'simhub-05-home-eawrc-configured' -MainWindow $mainWin
        }
        else {
            Add-Warning 'Could not find Game config. button'
        }

        # Click "WRC rival tower" in the left menu
        $menuItem = Find-BridgeElement -Tree $tree -Exact 'WRC rival tower' -MaxX 340
        if ($null -eq $menuItem) { $menuItem = Find-BridgeElement -Tree $tree -Contains 'WRC rival tower' -MaxX 340 }
        if ($null -ne $menuItem) {
            Click-BridgeElement $menuItem 'WRC rival tower (left menu)'
            Start-Sleep -Seconds 4
            $tree = Capture-SimHubScreen -Name 'simhub-out-01-top' -MainWindow $mainWin

            # Scroll to RACENET (signed out)
            Invoke-Bridge '/scroll?text=RACENET&pad=16' | Out-Null
            Start-Sleep -Seconds 1
            Capture-SimHubScreen -Name 'simhub-out-01b-racenet' -MainWindow $mainWin | Out-Null

            # Scroll to TOWER
            Invoke-Bridge '/scroll?text=TOWER&pad=16' | Out-Null
            Start-Sleep -Seconds 1
            Capture-SimHubScreen -Name 'simhub-out-02-tower' -MainWindow $mainWin | Out-Null

            # Scroll to APPEARANCE
            Invoke-Bridge '/scroll?text=APPEARANCE&pad=16' | Out-Null
            Start-Sleep -Seconds 1
            $tree = Capture-SimHubScreen -Name 'simhub-out-03-appearance' -MainWindow $mainWin

            # Click Preview button to capture Rival tower preview window
            $previewBtn = Find-BridgeElement -Tree $tree -AutomationId 'Preview' -MaxY 850
            if ($null -eq $previewBtn) { $previewBtn = Find-BridgeElement -Tree $tree -Exact 'Preview' -ClassLike '*Button*' -MinX 300 -MaxY 850 }
            if ($null -ne $previewBtn) {
                Click-BridgeElement $previewBtn 'Preview'
                Write-Note 'Clicked Preview; waiting for Rival tower preview window...'
                $previewWin = Find-WindowByName $proc.Id 'Rival tower preview' 15 $mainWin
                if ($null -ne $previewWin) {
                    Start-Sleep -Seconds 9
                    Capture-Screen -Name 'simhub-out-04-preview-window' -Window $previewWin
                    try { $previewWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch {}
                    Start-Sleep -Seconds 1
                }
                else {
                    Add-Warning 'Rival tower preview window did not appear'
                }
            }
            else {
                Add-Warning 'Preview button not found in SimHub APPEARANCE section'
            }

            # Expand both Web server and Save RaceNet data, then capture ADVANCED and ABOUT
            Invoke-Bridge '/expand?header=Web+server' | Out-Null
            Invoke-Bridge '/expand?header=Save+RaceNet+data' | Out-Null
            Start-Sleep -Milliseconds 600
            Invoke-Bridge '/scroll?text=ADVANCED&pad=16' | Out-Null
            Start-Sleep -Seconds 1
            Capture-SimHubScreen -Name 'simhub-out-05-advanced' -MainWindow $mainWin | Out-Null

            Invoke-Bridge '/scroll?bottom=1' | Out-Null
            Start-Sleep -Seconds 1
            Capture-SimHubScreen -Name 'simhub-out-06-about' -MainWindow $mainWin | Out-Null
        }
        else {
            Add-Warning 'Could not find WRC rival tower in SimHub left menu'
        }
    }
    finally {
        if ($null -ne $sh) { Stop-ProcessCleanly $sh.Process 'SimHubWPF.exe (Pass 1)' }
        Get-Process -Name 'SimHubWPF' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Wait-PortFree 8889 10 | Out-Null
        Wait-PortFree 18889 10 | Out-Null
    }

    Write-Note '=== PHASE 3: SimHub Pass 2 (Signed in as Driver + Pinned club + Stand-down) ==='
    Write-FakeSignIn
    $sh2 = $null
    $standDownProc = $null
    try {
        $sh2 = Start-SimHubReady $false
        $mainWin2 = $sh2.MainWindow
        $tree2 = Invoke-Bridge '/tree'

        $menuItem2 = Find-BridgeElement -Tree $tree2 -Exact 'WRC rival tower' -MaxX 340
        if ($null -eq $menuItem2) { $menuItem2 = Find-BridgeElement -Tree $tree2 -Contains 'WRC rival tower' -MaxX 340 }
        if ($null -ne $menuItem2) {
            Click-BridgeElement $menuItem2 'WRC rival tower (Pass 2)'
            Start-Sleep -Seconds 5
            $tree2 = Capture-SimHubScreen -Name 'simhub-in-01-top' -MainWindow $mainWin2

            # Scroll slightly to show full RACENET signed-in section cleanly
            Invoke-Bridge '/scroll?text=RACENET&pad=16' | Out-Null
            Start-Sleep -Seconds 1
            Capture-SimHubScreen -Name 'simhub-in-02-racenet' -MainWindow $mainWin2 | Out-Null

            # Back to top -> click Load my clubs -> select Example Rally Club
            Invoke-Bridge '/scroll?offset=0' | Out-Null
            Start-Sleep -Milliseconds 500
            $tree2 = Invoke-Bridge '/tree'
            $loadBtn = Find-BridgeElement -Tree $tree2 -Exact 'Load my clubs' -MinX 300
            if ($null -ne $loadBtn) {
                Click-BridgeElement $loadBtn 'Load my clubs'
                Start-Sleep -Seconds 3
                $sel = Invoke-Bridge '/select-club?name=Example+Rally+Club'
                Write-Note "Select club result: $($sel | ConvertTo-Json -Compress)"
                Start-Sleep -Seconds 1
                Capture-SimHubScreen -Name 'simhub-in-03-pinned-club' -MainWindow $mainWin2 | Out-Null
            }
            else {
                Add-Warning 'Load my clubs button not found in SimHub Pass 2'
            }

            # Stand-down: launch standalone app alongside SimHub!
            Write-Note 'Launching standalone app alongside SimHub for stand-down screenshot...'
            $standDownProc = Start-Process -FilePath $AppExe -WorkingDirectory (Split-Path -Parent $AppExe) -PassThru
            $null = $standDownProc.Handle
            Start-Sleep -Seconds 8
            Show-WindowFront $mainWin2
            Start-Sleep -Seconds 1
            Capture-SimHubScreen -Name 'simhub-in-04-stand-down' -MainWindow $mainWin2 | Out-Null
            Stop-ProcessCleanly $standDownProc 'WrcRivalOverlay.exe (stand-down)'
            $standDownProc = $null
        }
        else {
            Add-Warning 'Could not find WRC rival tower in SimHub left menu (Pass 2)'
        }
    }
    finally {
        Stop-ProcessCleanly $standDownProc 'WrcRivalOverlay.exe (stand-down cleanup)'
        if ($null -ne $sh2) { Stop-ProcessCleanly $sh2.Process 'SimHubWPF.exe (Pass 2)' }
        Get-Process -Name 'SimHubWPF' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Wait-PortFree 8889 10 | Out-Null
    }
}

try {
    Write-Note "PowerShell $($PSVersionTable.PSVersion) on $([Environment]::OSVersion.VersionString)"
    try {
        Set-DisplayResolution -Width 1920 -Height 1080 -Force -ErrorAction Stop
        Start-Sleep -Seconds 2
        Write-Note 'Set-DisplayResolution 1920x1080 OK'
    }
    catch {
        Add-Warning "Set-DisplayResolution failed: $($_.Exception.Message)"
    }
    Set-DarkMode
    Start-FakeRaceNetServer

    try {
        Capture-SimHubAll
    }
    catch {
        Add-Warning "SimHub capture failed: $($_.Exception.Message)"
    }
}
catch {
    Add-Warning "Top-level capture error: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)"
}
finally {
    Stop-FakeRaceNetServer
    $httpClient.Dispose()

    $simHubLog = Join-Path $SimHubDir 'Logs\SimHub.txt'
    if (Test-Path -LiteralPath $simHubLog) {
        Copy-Item -LiteralPath $simHubLog -Destination (Join-Path $OutDir 'SimHub.txt') -Force
    }
    foreach ($f in 'PluginsData\PluginsActivation.json', 'PluginsData\ContextSimhubSettings.json') {
        $p = Join-Path $SimHubDir $f
        if (Test-Path -LiteralPath $p) {
            Copy-Item -LiteralPath $p -Destination (Join-Path $OutDir (Split-Path -Leaf $p)) -Force
        }
    }

    Save-Text 'warnings.txt' $warnings
    Write-Note "Done. Warnings: $($warnings.Count)"
}
