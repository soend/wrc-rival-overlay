<#
.SYNOPSIS
Captures wiki screenshots of the standalone WRC rival tower app and the SimHub plugin on a Windows runner.

.DESCRIPTION
Switches Windows to dark mode on a 1920x1080 desktop, runs a local fake RaceNet HTTP server for signed-in states,
drives both the standalone app and SimHub through UI Automation, crops screenshots to each window's visible DWM
frame, and saves UI Automation trees with exact bounding rectangles (.tree.txt and .meta.json) for highlighting.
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
    public const uint MOUSEEVENTF_WHEEL = 0x0800;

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
            Write-Note "Saved desktop $fileName ($($screen.Width)x$($screen.Height))"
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
        Add-Warning "Cannot crop $fileName`: empty rect ($x1,$y1)-($x2,$y2)"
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

function Capture-Screen {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)]$Window,
        $CropWindow = $null,
        [switch]$FullDesktop,
        [switch]$KeepFocus,
        [int]$TreeSeconds = 25
    )

    if (-not $KeepFocus) {
        Show-WindowFront $Window
        Move-CursorAway
        Start-Sleep -Milliseconds 400
    }

    $cropTarget = if ($null -ne $CropWindow) { $CropWindow } else { $Window }
    $cropHwnd = [IntPtr]$cropTarget.Current.NativeWindowHandle
    $cropRect = Get-DwmRect $cropHwnd $cropTarget
    $savedRect = Save-CroppedPng "$Name.png" $cropRect
    if ($FullDesktop) {
        Save-DesktopPng "$Name-desktop.png"
    }
    if ($null -eq $savedRect) { $savedRect = $cropRect }

    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $textLines = New-Object System.Collections.Generic.List[string]
    $elements = New-Object System.Collections.Generic.List[object]
    $limit = 3500
    $deadline = (Get-Date).AddSeconds($TreeSeconds)
    $late = $false
    $stack = New-Object System.Collections.Generic.Stack[object]
    $stack.Push(@($Window, 0))

    while ($stack.Count -gt 0 -and $textLines.Count -lt $limit) {
        if ((Get-Date) -gt $deadline) { $late = $true; break }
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
                $rel = [pscustomobject]@{
                    x = $r.x - $savedRect.x
                    y = $r.y - $savedRect.y
                    w = $r.w
                    h = $r.h
                }
            }
            $rectStr = if ($null -ne $r) { "[$($r.x),$($r.y),$($r.w),$($r.h)]" } else { '[empty]' }
            $relStr = if ($null -ne $rel) { "[$($rel.x),$($rel.y),$($rel.w),$($rel.h)]" } else { '[empty]' }
            $textLines.Add(('  ' * $depth) + "$ct name='$elName' id='$elId' class='$elClass' rel=$relStr abs=$rectStr enabled=$($cur.IsEnabled) offscreen=$($cur.IsOffscreen)")
            $elements.Add([pscustomobject]@{
                depth = $depth
                controlType = $ct
                name = $elName
                automationId = $elId
                className = $elClass
                isEnabled = $cur.IsEnabled
                isOffscreen = $cur.IsOffscreen
                rect = $r
                rel = $rel
            })

            if ($depth -ge 35 -or $ct -eq 'ControlType.Document' -or $elClass -eq 'Chrome_RenderWidgetHostHWND') {
                continue
            }

            $children = New-Object System.Collections.Generic.List[object]
            $child = $walker.GetFirstChild($el)
            while ($null -ne $child -and ($textLines.Count + $children.Count) -lt $limit) {
                if ((Get-Date) -gt $deadline) { $late = $true; break }
                $children.Add($child)
                $child = $walker.GetNextSibling($child)
            }
            for ($i = $children.Count - 1; $i -ge 0; $i--) {
                $stack.Push(@($children[$i], ($depth + 1)))
            }
        }
        catch {
            $textLines.Add(('  ' * $depth) + "(element gone: $($_.Exception.Message))")
        }
    }
    if ($late) { $textLines.Add("(stopped after $TreeSeconds seconds)") }
    elseif ($textLines.Count -ge $limit -or $stack.Count -gt 0) { $textLines.Add("(stopped at $limit elements)") }

    Save-Text "$Name.tree.txt" $textLines
    $meta = [pscustomobject]@{
        name = $Name
        imageWidth = $savedRect.w
        imageHeight = $savedRect.h
        cropRect = $savedRect
        windowRect = (Get-RawWindowRect $cropHwnd)
        elementCount = $elements.Count
        elements = $elements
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
            for ($j = 0; $j -lt $owned.Count; $j++) {
                $result.Add($owned.Item($j))
            }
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

function Click-ElementCenter($element, [switch]$RightClick) {
    $box = Get-SafeRect $element.Current.BoundingRectangle
    if ($null -eq $box) { throw "Element '$($element.Current.Name)' has empty bounding rectangle" }
    $cx = [int]($box.x + $box.w / 2)
    $cy = [int]($box.y + $box.h / 2)
    [CaptureWin]::SetCursorPos($cx, $cy) | Out-Null
    Start-Sleep -Milliseconds 120
    if ($RightClick) {
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    else {
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [CaptureWin]::mouse_event([CaptureWin]::MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    Start-Sleep -Milliseconds 250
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
    if ($element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) {
        $pat.Toggle()
        return 'TogglePattern'
    }
    Click-ElementCenter $element
    return 'MouseClick'
}

function Set-ToggleState($element, [bool]$desiredOn) {
    $pat = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) {
        $isOn = ($pat.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
        if ($isOn -ne $desiredOn) {
            $pat.Toggle()
            Start-Sleep -Milliseconds 300
        }
        return
    }
    Click-ElementCenter $element
}

function Select-ComboItem($window, $combo, [string]$itemName) {
    $ecp = $null
    if ($combo.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$ecp)) {
        $ecp.Expand()
        Start-Sleep -Milliseconds 500
    }
    else {
        Click-ElementCenter $combo
        Start-Sleep -Milliseconds 500
    }
    $ae = [System.Windows.Automation.AutomationElement]
    $item = Find-ByName $combo $itemName ([System.Windows.Automation.ControlType]::ListItem)
    if ($null -eq $item) { $item = Find-ByName $window $itemName ([System.Windows.Automation.ControlType]::ListItem) }
    if ($null -eq $item) { $item = Find-ByName $ae::RootElement $itemName ([System.Windows.Automation.ControlType]::ListItem) }
    if ($null -eq $item) { $item = Find-ByNameContains $window $itemName ([System.Windows.Automation.ControlType]::ListItem) }
    if ($null -ne $item) {
        $how = Invoke-UiElement $item
        Write-Note "Selected ComboBox item '$itemName' via $how"
        Start-Sleep -Milliseconds 400
    }
    else {
        Add-Warning "Could not find ComboBox item '$itemName'"
    }
    if ($null -ne $ecp) {
        try { $ecp.Collapse() } catch {}
    }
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

function Find-ByAutomationId($root, [string]$id) {
    $ae = [System.Windows.Automation.AutomationElement]
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-PropertyCondition $ae::AutomationIdProperty $id))
}

function Find-ByNameContains($root, [string]$substring, $controlType = $null) {
    $ae = [System.Windows.Automation.AutomationElement]
    $cond = if ($null -ne $controlType) {
        New-PropertyCondition $ae::ControlTypeProperty $controlType
    }
    else {
        [System.Windows.Automation.Condition]::TrueCondition
    }
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    for ($i = 0; $i -lt $all.Count; $i++) {
        $el = $all.Item($i)
        try {
            if ($el.Current.Name -and $el.Current.Name.IndexOf($substring, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                return $el
            }
        }
        catch {}
    }
    return $null
}

function Find-LargestVerticalScroller($root) {
    $ae = [System.Windows.Automation.AutomationElement]
    $best = $null
    $bestScore = 0
    $scrollables = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-PropertyCondition $ae::IsScrollPatternAvailableProperty $true))
    for ($i = 0; $i -lt $scrollables.Count; $i++) {
        $el = $scrollables.Item($i)
        try {
            $sp = $null
            if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp)) {
                if ($sp.Current.VerticallyScrollable) {
                    $r = Get-SafeRect $el.Current.BoundingRectangle
                    if ($null -ne $r) {
                        $score = $r.w * $r.h
                        if ($score -gt $bestScore) {
                            $bestScore = $score
                            $best = $el
                        }
                    }
                }
            }
        }
        catch {}
    }
    return $best
}

# Fake local RaceNet HTTP server in a background PowerShell runspace.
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
    Write-Note "Wrote fake DPAPI signin.dat and $markerPath"
}

function Clear-FakeSignIn {
    foreach ($f in 'signin.dat', 'capture-racenet-url.txt') {
        $p = Join-Path $dataFolder $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
    }
}

function Reset-WrcTelemetryFolder([bool]$createEmptyConfig) {
    if (Test-Path -LiteralPath $wrcTelemetryFolder) {
        Remove-Item -LiteralPath $wrcTelemetryFolder -Recurse -Force
    }
    if ($createEmptyConfig) {
        New-Item -ItemType Directory -Force $wrcTelemetryFolder | Out-Null
        $cfg = "{`r`n  `"schema`": 2,`r`n  `"udp`": {`r`n    `"packets`": []`r`n  }`r`n}`r`n"
        [System.IO.File]::WriteAllText((Join-Path $wrcTelemetryFolder 'config.json'), $cfg, (New-Object System.Text.UTF8Encoding $false))
        Write-Note "Created empty WRC telemetry config at $wrcTelemetryFolder"
    }
    else {
        Write-Note "Removed WRC telemetry folder at $wrcTelemetryFolder"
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

function Capture-TrayMenu([int]$processId, $mainWindow) {
    Write-Note 'Minimizing standalone app to tray to capture tray context menu...'
    $ae = [System.Windows.Automation.AutomationElement]
    $hwnd = [IntPtr]$mainWindow.Current.NativeWindowHandle
    # SW_MINIMIZE = 6
    [CaptureWin]::ShowWindow($hwnd, 6) | Out-Null
    Start-Sleep -Seconds 3

    $trayBtn = $null
    $taskbar = $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-PropertyCondition $ae::ClassNameProperty 'Shell_TrayWnd'))
    if ($null -ne $taskbar) {
        $trayBtn = Find-ByNameContains $taskbar 'WRC rival tower' ([System.Windows.Automation.ControlType]::Button)
        if ($null -eq $trayBtn) {
            # Open notification overflow chevron
            $chevron = Find-ByNameContains $taskbar 'Notification Chevron' ([System.Windows.Automation.ControlType]::Button)
            if ($null -eq $chevron) { $chevron = Find-ByNameContains $taskbar 'Show hidden icons' ([System.Windows.Automation.ControlType]::Button) }
            if ($null -eq $chevron) { $chevron = Find-ByAutomationId $taskbar '1502' }
            if ($null -ne $chevron) {
                Write-Note "Clicking taskbar chevron '$($chevron.Current.Name)'"
                Click-ElementCenter $chevron
                Start-Sleep -Seconds 1
                foreach ($cls in 'NotifyIconOverflowWindow', 'TopLevelWindowForOverflowXamlIsland') {
                    $overflow = $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-PropertyCondition $ae::ClassNameProperty $cls))
                    if ($null -ne $overflow) {
                        $trayBtn = Find-ByNameContains $overflow 'WRC rival tower' ([System.Windows.Automation.ControlType]::Button)
                        if ($null -eq $trayBtn) { $trayBtn = Find-ByNameContains $overflow 'WRC rival tower' }
                        if ($null -ne $trayBtn) { break }
                    }
                }
            }
        }
    }

    if ($null -eq $trayBtn) {
        Save-DesktopPng 'app-tray-debug-desktop.png'
        Add-Warning 'Could not find WRC rival tower tray icon in taskbar or overflow'
        return
    }

    Write-Note "Found tray icon '$($trayBtn.Current.Name)'; right-clicking"
    Click-ElementCenter $trayBtn -RightClick
    Start-Sleep -Seconds 1
    Save-DesktopPng 'app-tray-menu-desktop.png'

    # Find the WPF ContextMenu popup belonging to the app process
    $menuCond = New-AndCondition @(
        (New-PropertyCondition $ae::ProcessIdProperty $processId),
        (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Menu)))
    $menu = $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $menuCond)
    if ($null -eq $menu) {
        # Try any top-level popup window owned by processId
        $pCond = New-PropertyCondition $ae::ProcessIdProperty $processId
        $allTop = $ae::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $pCond)
        for ($i = 0; $i -lt $allTop.Count; $i++) {
            $cand = $allTop.Item($i)
            $r = Get-SafeRect $cand.Current.BoundingRectangle
            if ($null -ne $r -and $r.w -ge 100 -and $r.w -le 500 -and $r.h -ge 60 -and $r.h -le 400) {
                $menu = $cand
                break
            }
        }
    }

    if ($null -ne $menu) {
        Capture-Screen -Name 'app-tray-menu' -Window $menu -KeepFocus
        # Click "Open" in the tray menu to restore main window
        $openItem = Find-ByName $menu 'Open'
        if ($null -ne $openItem) {
            Invoke-UiElement $openItem | Out-Null
            Start-Sleep -Seconds 1
        }
    }
    else {
        Add-Warning 'Right-clicked tray icon, but ContextMenu element was not found in UIA'
        # Restore by left-clicking tray icon
        Click-ElementCenter $trayBtn
        Start-Sleep -Seconds 1
    }
}

function Capture-StandaloneApp {
    Write-Note '=== PHASE 1: Standalone app (signed out + empty config.json) ==='
    if (Test-Path -LiteralPath $dataFolder) { Remove-Item -LiteralPath $dataFolder -Recurse -Force }
    Reset-WrcTelemetryFolder $true
    # Suppress first-minimize tray balloon so it doesn't obscure the tray menu
    New-Item -ItemType Directory -Force $dataFolder | Out-Null
    Set-Content -LiteralPath (Join-Path $dataFolder 'app.json') -Value '{"TrayNoticeShown":true}' -Encoding UTF8

    $proc = Start-Process -FilePath $AppExe -WorkingDirectory (Split-Path -Parent $AppExe) -PassThru
    $null = $proc.Handle
    try {
        $window = Find-WindowByName $proc.Id 'WRC rival tower' 30
        if ($null -eq $window) {
            Save-DesktopPng 'app-error-no-window.png'
            throw 'Standalone app window did not appear within 30s'
        }
        Move-WindowSafe $window 120 80 1080 720
        Start-Sleep -Seconds 5
        Capture-Screen -Name 'app-01-dashboard-first-start' -Window $window

        # Open Sign in to RaceNet window and capture it
        $signInBtn = Find-ByName $window 'Sign in to RaceNet' ([System.Windows.Automation.ControlType]::Button)
        if ($null -ne $signInBtn) {
            Invoke-UiElement $signInBtn | Out-Null
            Write-Note 'Clicked Sign in to RaceNet; waiting for Sign in window'
            $signInWin = Find-WindowByName $proc.Id 'Sign in to RaceNet' 15 $window
            if ($null -ne $signInWin) {
                Start-Sleep -Seconds 7
                Capture-Screen -Name 'app-01b-signin-window' -Window $signInWin
                try {
                    $signInWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
                    Start-Sleep -Seconds 1
                }
                catch {}
            }
            else {
                Add-Warning 'Sign in to RaceNet window did not appear'
            }
        }

        # Appearance tab (default Split 2)
        $tabApp = Find-ByName $window 'Appearance' ([System.Windows.Automation.ControlType]::TabItem)
        if ($null -ne $tabApp) {
            Invoke-UiElement $tabApp | Out-Null
            Start-Sleep -Seconds 4
            Capture-Screen -Name 'app-03-appearance' -Window $window

            # Scroll left column of Appearance down to Place and size + Colours
            $scroller = Find-LargestVerticalScroller $window
            if ($null -ne $scroller) {
                $sp = $scroller.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                foreach ($pct in 48, 56) {
                    $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, [double]$pct)
                    Start-Sleep -Milliseconds 800
                    Capture-Screen -Name "app-03b-appearance-look-$pct" -Window $window
                }
                $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0.0)
                Start-Sleep -Milliseconds 500
            }
            else {
                Add-Warning 'Could not find vertical ScrollViewer on Appearance tab'
            }

            # Rally standings preview step
            $standingsBtn = Find-ByName $window 'Rally standings' ([System.Windows.Automation.ControlType]::RadioButton)
            if ($null -ne $standingsBtn) {
                Invoke-UiElement $standingsBtn | Out-Null
                Start-Sleep -Seconds 2
                Capture-Screen -Name 'app-04-appearance-standings' -Window $window
            }
        }

        # More tab (default 1080x720 AND taller 1080x960 so About is never cut off)
        $tabMore = Find-ByName $window 'More' ([System.Windows.Automation.ControlType]::TabItem)
        if ($null -ne $tabMore) {
            Invoke-UiElement $tabMore | Out-Null
            Start-Sleep -Seconds 2
            Capture-Screen -Name 'app-05-more-720' -Window $window
            Move-WindowSafe $window 120 40 1080 960
            Start-Sleep -Seconds 1
            Capture-Screen -Name 'app-05-more-tall' -Window $window
            Move-WindowSafe $window 120 80 1080 720
            Start-Sleep -Milliseconds 600
        }

        # Return to Dashboard, minimize to tray, capture tray menu, then exit dialog
        $tabDash = Find-ByName $window 'Dashboard' ([System.Windows.Automation.ControlType]::TabItem)
        if ($null -ne $tabDash) { Invoke-UiElement $tabDash | Out-Null; Start-Sleep -Seconds 1 }

        try {
            Capture-TrayMenu $proc.Id $window
        }
        catch {
            Add-Warning "Capture-TrayMenu failed: $($_.Exception.Message)"
        }

        Show-WindowFront $window
        Start-Sleep -Milliseconds 500
        $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        $exitWin = Find-WindowByName $proc.Id 'Exit WRC rival tower?' 10 $window
        if ($null -ne $exitWin) {
            Start-Sleep -Milliseconds 600
            Capture-Screen -Name 'app-06-exit-dialog' -Window $exitWin
            Capture-Screen -Name 'app-06-exit-dialog-in-window' -Window $exitWin -CropWindow $window
            $exitBtn = Find-ByName $exitWin 'Exit' ([System.Windows.Automation.ControlType]::Button)
            if ($null -ne $exitBtn) {
                Invoke-UiElement $exitBtn | Out-Null
                $proc.WaitForExit(15000) | Out-Null
                Write-Note "Standalone app (Pass 1) exited with $($proc.ExitCode)"
            }
        }
    }
    finally {
        Stop-ProcessCleanly $proc 'WrcRivalOverlay.exe (Pass 1)'
        Wait-PortFree 8889 10 | Out-Null
    }

    Write-Note '=== PHASE 2: Standalone app (signed in + telemetry + test tower + pinned club) ==='
    Write-FakeSignIn
    Reset-WrcTelemetryFolder $true
    $proc2 = Start-Process -FilePath $AppExe -WorkingDirectory (Split-Path -Parent $AppExe) -PassThru
    $null = $proc2.Handle
    try {
        $window2 = Find-WindowByName $proc2.Id 'WRC rival tower' 30
        if ($null -eq $window2) { throw 'Standalone app (Pass 2) window did not appear' }
        Move-WindowSafe $window2 120 80 1080 720
        Start-Sleep -Seconds 5
        Capture-Screen -Name 'app-07-telemetry-switch-on' -Window $window2

        # Click "Switch telemetry on"
        $switchBtn = Find-ByName $window2 'Switch telemetry on' ([System.Windows.Automation.ControlType]::Button)
        if ($null -ne $switchBtn) {
            Invoke-UiElement $switchBtn | Out-Null
            Start-Sleep -Seconds 3
            Capture-Screen -Name 'app-08-dashboard-ready' -Window $window2
        }
        else {
            Add-Warning 'Could not find Switch telemetry on button'
        }

        # Turn ON Show test tower and wait for mid-stage split
        $testToggle = Find-ByName $window2 'Show test tower' ([System.Windows.Automation.ControlType]::CheckBox)
        if ($null -eq $testToggle) { $testToggle = Find-ByName $window2 'Show test tower' }
        if ($null -ne $testToggle) {
            Set-ToggleState $testToggle $true
            Start-Sleep -Seconds 8
            Capture-Screen -Name 'app-09-dashboard-address-test-tower' -Window $window2
            Set-ToggleState $testToggle $false
            Start-Sleep -Seconds 1
        }
        else {
            Add-Warning 'Could not find Show test tower toggle in Pass 2'
        }

        # Click "Load my clubs" and select "Example Rally Club"
        $loadClubsBtn = Find-ByName $window2 'Load my clubs' ([System.Windows.Automation.ControlType]::Button)
        if ($null -ne $loadClubsBtn) {
            Invoke-UiElement $loadClubsBtn | Out-Null
            Start-Sleep -Seconds 3
            $clubCombo = Find-ByName $window2 'Pinned club' ([System.Windows.Automation.ControlType]::ComboBox)
            if ($null -eq $clubCombo) { $clubCombo = Find-ByAutomationId $window2 'PinnedClub' }
            if ($null -ne $clubCombo) {
                Select-ComboItem $window2 $clubCombo 'Example Rally Club'
                Start-Sleep -Seconds 1
            }
            Capture-Screen -Name 'app-10-dashboard-club-selected' -Window $window2
        }
    }
    finally {
        Stop-ProcessCleanly $proc2 'WrcRivalOverlay.exe (Pass 2)'
        Wait-PortFree 8889 10 | Out-Null
    }

    $appLogs = Join-Path $dataFolder 'logs'
    if (Test-Path -LiteralPath $appLogs) {
        Copy-Item -LiteralPath $appLogs -Destination (Join-Path $OutDir 'app-logs') -Recurse -Force
    }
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
                $best = $w
                $bestArea = $area
            }
        }
        catch {}
    }
    return $best
}

function Dismiss-SimHubDialogs([int]$processId, [ref]$dialogIndex, [int]$maxSeconds = 80) {
    $deadline = (Get-Date).AddSeconds($maxSeconds)
    $stableTicks = 0
    $mainWin = $null

    while ((Get-Date) -lt $deadline) {
        $wins = Get-ProcessWindows $processId
        $mainWin = Get-SimHubMainWindow $processId
        $dialogs = New-Object System.Collections.Generic.List[object]
        foreach ($w in $wins) {
            if ($null -ne $mainWin) {
                try {
                    if ([System.Windows.Automation.Automation]::Compare($w, $mainWin)) { continue }
                }
                catch {}
            }
            try {
                $r = Get-SafeRect $w.Current.BoundingRectangle
                if ($null -eq $r -or $r.w -lt 80 -or $r.h -lt 50) { continue }
                $ae = [System.Windows.Automation.AutomationElement]
                $anyBtn = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Button)))
                if ($null -eq $anyBtn) { continue }
                $dialogs.Add($w)
            }
            catch {}
        }

        if ($dialogs.Count -gt 0) {
            $stableTicks = 0
            foreach ($dlg in $dialogs) {
                $dialogIndex.Value++
                $idx = $dialogIndex.Value
                $title = ''
                try { $title = [string]$dlg.Current.Name } catch {}
                Write-Note "SimHub dialog #$idx`: '$title'"
                Capture-Screen -Name ('simhub-dialog-{0:00}' -f $idx) -Window $dlg -FullDesktop

                $allText = ''
                $ae = [System.Windows.Automation.AutomationElement]
                $texts = $dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-PropertyCondition $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Text)))
                for ($i = 0; $i -lt $texts.Count; $i++) {
                    try { $allText += ' ' + $texts.Item($i).Current.Name } catch {}
                }
                $allText = "$title $allText"
                Write-Note "SimHub dialog #$idx text: $($allText.Substring(0, [math]::Min(240, $allText.Length)))"

                $preferButtons = if ($allText -match 'WRC rival tower|new plugin|plugin') {
                    @('Yes', 'Enable', 'OK', 'Accept', 'Continue')
                }
                elseif ($allText -match 'license|agreement|terms|welcome|eula|privacy') {
                    @('Accept', 'I Agree', 'Agree', 'OK', 'Continue', 'Next', 'Yes')
                }
                elseif ($allText -match 'update|version|donate|support|sponsor|changelog|news') {
                    @('No', 'Later', 'Remind me later', 'Skip', 'Close', 'Cancel', 'OK')
                }
                else {
                    @('Yes', 'OK', 'Accept', 'Continue', 'Close', 'Cancel', 'No')
                }

                $clicked = $false
                foreach ($bName in $preferButtons) {
                    $btn = Find-ByName $dlg $bName ([System.Windows.Automation.ControlType]::Button)
                    if ($null -eq $btn) { $btn = Find-ByNameContains $dlg $bName ([System.Windows.Automation.ControlType]::Button) }
                    if ($null -ne $btn) {
                        try {
                            Show-WindowFront $dlg
                            $how = Invoke-UiElement $btn
                            Write-Note "Clicked '$($btn.Current.Name)' on dialog #$idx via $how"
                            $clicked = $true
                            break
                        }
                        catch {}
                    }
                }
                if (-not $clicked) {
                    try { $dlg.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch {}
                }
                Start-Sleep -Seconds 2
            }
        }
        elseif ($null -ne $mainWin) {
            # Check for in-window MahApps Yes/No modal dialog inside SimHub
            $inWinHandled = $false
            $yesBtn = Find-ByName $mainWin 'Yes' ([System.Windows.Automation.ControlType]::Button)
            $noBtn = Find-ByName $mainWin 'No' ([System.Windows.Automation.ControlType]::Button)
            if ($null -ne $yesBtn -and $null -ne $noBtn -and $yesBtn.Current.IsEnabled -and -not $yesBtn.Current.IsOffscreen -and -not $noBtn.Current.IsOffscreen) {
                $dialogIndex.Value++
                $idx = $dialogIndex.Value
                Write-Note "Detected in-window Yes/No dialog #$idx inside SimHub"
                Capture-Screen -Name ('simhub-inwin-dialog-{0:00}' -f $idx) -Window $mainWin
                Invoke-UiElement $yesBtn | Out-Null
                Write-Note "Clicked in-window 'Yes' on #$idx"
                $inWinHandled = $true
                $stableTicks = 0
                Start-Sleep -Seconds 2
            }
            if (-not $inWinHandled) {
                $stableTicks++
                if ($stableTicks -ge 4) {
                    Write-Note "SimHub main window is stable ('$($mainWin.Current.Name)')"
                    return $mainWin
                }
            }
        }
        Start-Sleep -Seconds 2
    }
    return $mainWin
}

function Capture-SimHub {
    param(
        [string]$Prefix,
        [bool]$SignedIn
    )

    Write-Note "=== SIMHUB PASS ($Prefix, SignedIn=$SignedIn) ==="
    if ($SignedIn) {
        Write-FakeSignIn
    }
    else {
        Clear-FakeSignIn
        $settingsFile = Join-Path $dataFolder 'settings.json'
        if (Test-Path -LiteralPath $settingsFile) { Remove-Item -LiteralPath $settingsFile -Force }
    }

    $simHubExe = Join-Path $SimHubDir 'SimHubWPF.exe'
    $proc = Start-Process -FilePath $simHubExe -WorkingDirectory $SimHubDir -PassThru
    $null = $proc.Handle
    $dialogIdx = 0
    $standDownAppProc = $null
    try {
        Start-Sleep -Seconds 5
        $mainWin = Dismiss-SimHubDialogs $proc.Id ([ref]$dialogIdx) 90
        if ($null -eq $mainWin) {
            Save-DesktopPng "$Prefix-error-no-main-window.png"
            throw "SimHub main window did not appear for $Prefix"
        }

        Move-WindowSafe $mainWin 100 50 1400 920
        Start-Sleep -Seconds 2
        $mainWin = Dismiss-SimHubDialogs $proc.Id ([ref]$dialogIdx) 15
        if ($null -eq $mainWin) { $mainWin = Get-SimHubMainWindow $proc.Id }

        Capture-Screen -Name "$Prefix-01-home" -Window $mainWin

        # On signed-out pass, select EA WRC and open Game config
        if (-not $SignedIn) {
            $changeGame = Find-ByNameContains $mainWin 'Change active game'
            if ($null -eq $changeGame) { $changeGame = Find-ByNameContains $mainWin 'Select game' }
            if ($null -ne $changeGame) {
                Write-Note "Clicking '$($changeGame.Current.Name)'"
                Show-WindowFront $mainWin
                try { Invoke-UiElement $changeGame | Out-Null } catch { Click-ElementCenter $changeGame }
                Start-Sleep -Seconds 2
                Capture-Screen -Name "$Prefix-02-game-picker" -Window $mainWin

                $eaWrc = Find-ByNameContains $mainWin 'EA WRC'
                if ($null -eq $eaWrc) { $eaWrc = Find-ByNameContains $mainWin 'EA Sports WRC' }
                if ($null -ne $eaWrc) {
                    Write-Note "Selecting game '$($eaWrc.Current.Name)'"
                    try { Invoke-UiElement $eaWrc | Out-Null } catch { Click-ElementCenter $eaWrc }
                    Start-Sleep -Seconds 5
                    $mainWin = Dismiss-SimHubDialogs $proc.Id ([ref]$dialogIdx) 12
                    if ($null -eq $mainWin) { $mainWin = Get-SimHubMainWindow $proc.Id }
                    Capture-Screen -Name "$Prefix-03-home-eawrc" -Window $mainWin

                    $gameCfg = Find-ByNameContains $mainWin 'Game config'
                    if ($null -ne $gameCfg) {
                        Write-Note "Clicking '$($gameCfg.Current.Name)'"
                        Show-WindowFront $mainWin
                        try { Invoke-UiElement $gameCfg | Out-Null } catch { Click-ElementCenter $gameCfg }
                        Start-Sleep -Seconds 3
                        Capture-Screen -Name "$Prefix-04-game-config-before" -Window $mainWin

                        # If SimHub offers a Configure / Fix button for EA WRC telemetry, click it!
                        $configuredText = Find-ByNameContains $mainWin 'Game is properly configured'
                        if ($null -eq $configuredText) {
                            foreach ($fixLabel in 'Configure now', 'Configure game', 'Configure', 'Fix') {
                                $fixBtn = Find-ByNameContains $mainWin $fixLabel ([System.Windows.Automation.ControlType]::Button)
                                if ($null -ne $fixBtn -and -not $fixBtn.Current.IsOffscreen) {
                                    Write-Note "Clicking telemetry fix button '$($fixBtn.Current.Name)'"
                                    try { Invoke-UiElement $fixBtn | Out-Null } catch { Click-ElementCenter $fixBtn }
                                    Start-Sleep -Seconds 3
                                    Capture-Screen -Name "$Prefix-04b-game-config-after" -Window $mainWin
                                    break
                                }
                            }
                        }

                        # Close Game config view (look for Back/Close/Home)
                        $backBtn = Find-ByName $mainWin 'Home'
                        if ($null -ne $backBtn) {
                            try { Invoke-UiElement $backBtn | Out-Null } catch { Click-ElementCenter $backBtn }
                            Start-Sleep -Seconds 2
                            Capture-Screen -Name "$Prefix-05-home-eawrc-configured" -Window $mainWin
                        }
                    }
                }
                else {
                    Add-Warning 'Could not find EA WRC in SimHub game picker'
                }
            }
            else {
                Add-Warning 'Could not find Change active game on SimHub Home'
            }
        }

        # Open "WRC rival tower" from the left menu
        $menuItem = Find-ByName $mainWin 'WRC rival tower'
        if ($null -eq $menuItem) { $menuItem = Find-ByNameContains $mainWin 'WRC rival tower' }
        if ($null -eq $menuItem) {
            Write-Note 'WRC rival tower not in left menu; checking Settings -> Plugins'
            $settingsMenu = Find-ByName $mainWin 'Settings'
            if ($null -ne $settingsMenu) {
                Show-WindowFront $mainWin
                try { Invoke-UiElement $settingsMenu | Out-Null } catch { Click-ElementCenter $settingsMenu }
                Start-Sleep -Seconds 2
                $pluginsTab = Find-ByName $mainWin 'Plugins'
                if ($null -ne $pluginsTab) {
                    try { Invoke-UiElement $pluginsTab | Out-Null } catch { Click-ElementCenter $pluginsTab }
                    Start-Sleep -Seconds 2
                    Capture-Screen -Name "$Prefix-05b-settings-plugins" -Window $mainWin
                }
            }
            $menuItem = Find-ByNameContains $mainWin 'WRC rival tower'
        }

        if ($null -ne $menuItem) {
            Write-Note "Opening 'WRC rival tower' plugin screen"
            Show-WindowFront $mainWin
            try { Invoke-UiElement $menuItem | Out-Null } catch { Click-ElementCenter $menuItem }
            Start-Sleep -Seconds 5
            Capture-Screen -Name "$Prefix-06-plugin-top" -Window $mainWin

            $pluginScroller = Find-LargestVerticalScroller $mainWin

            if (-not $SignedIn) {
                if ($null -ne $pluginScroller) {
                    $sp = $pluginScroller.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                    Write-Note "Plugin ScrollViewer VerticalViewSize=$($sp.Current.VerticalViewSize)"

                    # Capture each section cleanly by stepping down
                    foreach ($step in @(
                        @{ pct = 28; slug = 'tower' },
                        @{ pct = 58; slug = 'appearance' },
                        @{ pct = 82; slug = 'appearance-bottom' },
                        @{ pct = 100; slug = 'bottom' }
                    )) {
                        try {
                            $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, [double]$step.pct)
                            Start-Sleep -Seconds 1
                            Capture-Screen -Name "$Prefix-07-plugin-$($step.slug)" -Window $mainWin
                        }
                        catch {
                            Add-Warning "Scroll $($step.pct)% failed: $($_.Exception.Message)"
                        }
                    }

                    # Expand both Web server and Save RaceNet data under ADVANCED and capture
                    foreach ($expName in 'Web server', 'Save RaceNet data') {
                        $exp = Find-ByName $mainWin $expName
                        if ($null -ne $exp) {
                            $ecp = $null
                            if ($exp.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$ecp)) {
                                $ecp.Expand()
                                Write-Note "Expanded '$expName' via ExpandCollapsePattern"
                            }
                            else {
                                Click-ElementCenter $exp
                                Write-Note "Clicked '$expName' to expand"
                            }
                            Start-Sleep -Milliseconds 600
                        }
                        else {
                            Add-Warning "Could not find expander '$expName'"
                        }
                    }
                    try { $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100.0) } catch {}
                    Start-Sleep -Seconds 1
                    Capture-Screen -Name "$Prefix-08-plugin-advanced-expanded" -Window $mainWin

                    # Scroll back to APPEARANCE and click Preview to capture Rival tower preview window
                    try { $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 75.0) } catch {}
                    Start-Sleep -Seconds 1
                    $previewBtn = Find-ByName $mainWin 'Preview' ([System.Windows.Automation.ControlType]::Button)
                    if ($null -ne $previewBtn) {
                        Show-WindowFront $mainWin
                        Invoke-UiElement $previewBtn | Out-Null
                        Write-Note 'Clicked Preview; waiting for Rival tower preview window'
                        $previewWin = Find-WindowByName $proc.Id 'Rival tower preview' 15 $mainWin
                        if ($null -ne $previewWin) {
                            # Wait ~9s so test tower advances to Split 2
                            Start-Sleep -Seconds 9
                            Capture-Screen -Name "$Prefix-09-preview-window" -Window $previewWin
                            try { $previewWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch {}
                            Start-Sleep -Seconds 1
                        }
                        else {
                            Add-Warning 'Rival tower preview window did not appear'
                        }
                    }
                    else {
                        Add-Warning 'Preview button not found on plugin screen'
                    }
                }
            }
            else {
                # Signed in pass: Load my clubs -> select Example Rally Club -> capture
                $loadBtn = Find-ByName $mainWin 'Load my clubs' ([System.Windows.Automation.ControlType]::Button)
                if ($null -eq $loadBtn) { $loadBtn = Find-ByName $mainWin 'Load my clubs' }
                if ($null -ne $loadBtn) {
                    Show-WindowFront $mainWin
                    Invoke-UiElement $loadBtn | Out-Null
                    Start-Sleep -Seconds 3
                    $clubCombo = Find-ByAutomationId $mainWin 'PinnedClub'
                    if ($null -ne $clubCombo) {
                        Select-ComboItem $mainWin $clubCombo 'Example Rally Club'
                        Start-Sleep -Seconds 1
                    }
                    Capture-Screen -Name "$Prefix-07-plugin-pinned-club" -Window $mainWin
                }

                # Stand-down state: start standalone app while SimHub is open on the plugin screen
                Write-Note 'Starting standalone app alongside SimHub to capture plugin stand-down banner...'
                $standDownAppProc = Start-Process -FilePath $AppExe -WorkingDirectory (Split-Path -Parent $AppExe) -PassThru
                $null = $standDownAppProc.Handle
                Start-Sleep -Seconds 7
                Show-WindowFront $mainWin
                Start-Sleep -Seconds 1
                Capture-Screen -Name "$Prefix-08-plugin-stand-down" -Window $mainWin
                Stop-ProcessCleanly $standDownAppProc 'WrcRivalOverlay.exe (stand-down)'
                $standDownAppProc = $null
            }
        }
        else {
            Add-Warning "Could not locate 'WRC rival tower' in SimHub UI for $Prefix"
        }
    }
    finally {
        Stop-ProcessCleanly $standDownAppProc 'WrcRivalOverlay.exe (stand-down cleanup)'
        Stop-ProcessCleanly $proc "SimHubWPF.exe ($Prefix)"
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
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    Write-Note "VirtualScreen: $($screen.Width)x$($screen.Height) at $($screen.Left),$($screen.Top)"

    Set-DarkMode
    Start-FakeRaceNetServer

    try {
        Capture-StandaloneApp
    }
    catch {
        Add-Warning "Standalone app capture failed: $($_.Exception.Message)"
    }

    Reset-WrcTelemetryFolder $true
    try {
        Capture-SimHub -Prefix 'simhub-out' -SignedIn $false
    }
    catch {
        Add-Warning "SimHub signed-out capture failed: $($_.Exception.Message)"
    }

    try {
        Capture-SimHub -Prefix 'simhub-in' -SignedIn $true
    }
    catch {
        Add-Warning "SimHub signed-in capture failed: $($_.Exception.Message)"
    }
}
catch {
    Add-Warning "Top-level capture error: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)"
}
finally {
    Stop-FakeRaceNetServer

    $simHubLog = Join-Path $SimHubDir 'Logs\SimHub.txt'
    if (Test-Path -LiteralPath $simHubLog) {
        Copy-Item -LiteralPath $simHubLog -Destination (Join-Path $OutDir 'SimHub.txt') -Force
        Write-Note 'Copied SimHub.txt'
    }
    $pluginsData = Join-Path $SimHubDir 'PluginsData'
    if (Test-Path -LiteralPath $pluginsData) {
        $listing = @(Get-ChildItem -LiteralPath $pluginsData -Recurse -File -ErrorAction SilentlyContinue |
            Sort-Object FullName | ForEach-Object { $_.FullName.Substring($SimHubDir.Length + 1) })
        Save-Text 'simhub-pluginsdata.txt' $listing
    }

    Save-Text 'warnings.txt' $warnings
    Write-Note "Done. Warnings: $($warnings.Count)"
}
