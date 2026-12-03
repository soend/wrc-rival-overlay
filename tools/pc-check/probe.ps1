# Serves a test overlay on 127.0.0.1 so the PC checks can be run before the
# plugin exists. It answers the same paths the plugin will: / for the page and
# /events for a server-sent event stream that ticks once a second.
#
# Run from a normal (not administrator) PowerShell window:
#   powershell -ExecutionPolicy Bypass -File tools\pc-check\probe.ps1
# Stop it with Ctrl+C. -Mode http or -Mode tcp forces one server type.

param(
    [int]$Port = 8889,
    [ValidateSet('auto', 'http', 'tcp')][string]$Mode = 'auto'
)

$ErrorActionPreference = 'Stop'

$page = @'
<!doctype html>
<html><head><meta charset="utf-8"><title>probe</title><style>
html, body { margin: 0; background: transparent; }
#box { position: absolute; top: 20px; right: 20px; padding: 12px 16px;
       background: rgba(0, 0, 0, 0.6); color: #fff; font: 24px sans-serif;
       border: 3px solid #2ecc40; }
</style></head><body><div id="box">connecting</div><script>
var box = document.getElementById('box');
var connects = 0;
var es = new EventSource('/events');
es.onopen = function () { connects++; };
es.addEventListener('tick', function (e) {
  box.style.borderColor = '#2ecc40';
  box.textContent = 'tick ' + e.data + ', connects ' + connects;
});
es.onerror = function () {
  box.style.borderColor = '#ff4136';
  box.textContent = 'no connection, retrying, connects ' + connects;
};
</script></body></html>
'@
$pageBytes = [Text.Encoding]::UTF8.GetBytes($page)
$utf8 = New-Object System.Text.UTF8Encoding $false

function Write-Log([string]$text) {
    Write-Host ('{0:HH:mm:ss} {1}' -f (Get-Date), $text)
}

function Test-Admin {
    if (-not $IsWindows -and $PSVersionTable.PSEdition -eq 'Core') { return $false }
    $principal = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Start-Http([string]$prefix) {
    $listener = New-Object System.Net.HttpListener
    $listener.Prefixes.Add($prefix)
    try {
        $listener.Start()
        Write-Log "RESULT HttpListener started on $prefix"
        return $listener
    } catch {
        Write-Log "RESULT HttpListener failed on ${prefix}: $($_.Exception.Message)"
        return $null
    }
}

function Send-Ticks($clients, [int]$tick) {
    foreach ($writer in @($clients)) {
        try {
            $writer.Write("event: tick`ndata: $tick`n`n")
            $writer.Flush()
        } catch {
            Write-Log 'event stream closed'
            [void]$clients.Remove($writer)
        }
    }
}

function Serve-Http($listener) {
    $clients = New-Object System.Collections.ArrayList
    $tick = 0
    $nextTick = [DateTime]::UtcNow.AddSeconds(1)
    $pending = $listener.GetContextAsync()
    while ($true) {
        if ($pending.Wait(200)) {
            $ctx = $pending.Result
            $pending = $listener.GetContextAsync()
            $path = $ctx.Request.Url.AbsolutePath
            Write-Log "GET $path from $($ctx.Request.UserAgent)"
            $response = $ctx.Response
            if ($path -eq '/events') {
                $response.ContentType = 'text/event-stream'
                $response.AddHeader('Cache-Control', 'no-cache')
                $response.SendChunked = $true
                $writer = New-Object System.IO.StreamWriter($response.OutputStream, $utf8)
                $writer.Write("retry: 2000`n`n")
                $writer.Flush()
                [void]$clients.Add($writer)
            } else {
                $response.ContentType = 'text/html; charset=utf-8'
                $response.ContentLength64 = $pageBytes.Length
                $response.OutputStream.Write($pageBytes, 0, $pageBytes.Length)
                $response.Close()
            }
        }
        if ([DateTime]::UtcNow -ge $nextTick) {
            $tick++
            $nextTick = $nextTick.AddSeconds(1)
            Send-Ticks $clients $tick
        }
    }
}

function Read-RequestPath($stream) {
    $stream.ReadTimeout = 2000
    $buffer = New-Object byte[] 4096
    $text = ''
    while ($text -notmatch "`r`n`r`n") {
        $count = $stream.Read($buffer, 0, $buffer.Length)
        if ($count -le 0) { break }
        $text += [Text.Encoding]::ASCII.GetString($buffer, 0, $count)
    }
    if ($text -match '^GET (\S+) ') { return $Matches[1] }
    return $null
}

function Serve-Tcp([int]$port) {
    $listener = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback, $port)
    try {
        $listener.Start()
        Write-Log "RESULT TcpListener started on 127.0.0.1:$port"
    } catch {
        Write-Log "RESULT TcpListener failed on 127.0.0.1:${port}: $($_.Exception.Message)"
        return
    }
    $clients = New-Object System.Collections.ArrayList
    $tick = 0
    $nextTick = [DateTime]::UtcNow.AddSeconds(1)
    while ($true) {
        if ($listener.Pending()) {
            $client = $listener.AcceptTcpClient()
            $stream = $client.GetStream()
            try {
                $path = Read-RequestPath $stream
                Write-Log "GET $path"
                $writer = New-Object System.IO.StreamWriter($stream, $utf8)
                $writer.NewLine = "`r`n"
                if ($path -eq '/events') {
                    $writer.Write("HTTP/1.1 200 OK`r`nContent-Type: text/event-stream`r`nCache-Control: no-cache`r`nConnection: keep-alive`r`n`r`nretry: 2000`n`n")
                    $writer.Flush()
                    [void]$clients.Add($writer)
                } else {
                    $writer.Write("HTTP/1.1 200 OK`r`nContent-Type: text/html; charset=utf-8`r`nContent-Length: $($pageBytes.Length)`r`nConnection: close`r`n`r`n")
                    $writer.Flush()
                    $stream.Write($pageBytes, 0, $pageBytes.Length)
                    $client.Close()
                }
            } catch {
                Write-Log "request failed: $($_.Exception.Message)"
                $client.Close()
            }
        } else {
            Start-Sleep -Milliseconds 100
        }
        if ([DateTime]::UtcNow -ge $nextTick) {
            $tick++
            $nextTick = $nextTick.AddSeconds(1)
            Send-Ticks $clients $tick
        }
    }
}

Write-Log "RESULT running as administrator: $(Test-Admin)"
Write-Log "RESULT PowerShell $($PSVersionTable.PSVersion), .NET $([Environment]::Version)"

if ($Mode -ne 'tcp') {
    $listener = Start-Http "http://127.0.0.1:$Port/"
    if (-not $listener) { $listener = Start-Http "http://localhost:$Port/" }
    if ($listener) {
        Write-Log "Open $($listener.Prefixes | Select-Object -First 1) in a browser or a Streamlabs browser source. Ctrl+C stops."
        try { Serve-Http $listener } finally { $listener.Stop() }
        return
    }
    if ($Mode -eq 'http') { return }
}

Write-Log "Open http://127.0.0.1:$Port/ in a browser or a Streamlabs browser source. Ctrl+C stops."
Serve-Tcp $Port
