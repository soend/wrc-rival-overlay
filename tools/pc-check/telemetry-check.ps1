# Checks EA Sports WRC's telemetry folder on the gaming PC, to settle what a host without SimHub can rely on.
# It answers: what SimHub put in the game's config.json, whether a second packet structure on a port of its own
# loads next to it, how the packets look on the wire, and whether the game or SimHub rewrites the file.
#
# Run from a normal (not administrator) PowerShell window, one mode at a time:
#   powershell -ExecutionPolicy Bypass -File telemetry-check.ps1 -Mode inspect
#
#   inspect  Reads the folder and changes nothing. Run it as often as you like.
#   install  Adds a structure file, udp\rivaltower_check.json, and five entries for it to config.json.
#            The game must be closed. config.json is copied to the report folder first.
#   listen   Receives the packets on 127.0.0.1 and saves them. Press Q to stop.
#   remove   Takes the five entries and the structure file out again. The game must be closed.
#
# Every run adds to report.txt in %LOCALAPPDATA%\WrcRivalOverlay\telemetry-check and says where that is.
# The report holds no names: the path to your user folder is written as %USERPROFILE%.

param(
    [ValidateSet('inspect', 'install', 'listen', 'remove')][string]$Mode = 'inspect',
    [int]$Port = 20790,
    # The next three are for testing the script away from the gaming PC.
    [string]$TelemetryFolder = '',
    [string]$ReportFolder = '',
    [int]$Seconds = 0,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$Invariant = [System.Globalization.CultureInfo]::InvariantCulture
# Numbers in the report read the same on every PC. The files this script writes ask for this culture by name anyway.
[System.Threading.Thread]::CurrentThread.CurrentCulture = $Invariant

$StructureId = 'rivaltower_check'

# The structure this script asks the game for. The header goes in front of every packet.
$HeaderChannels = @('packet_4cc', 'packet_uid')
$PacketOrder = @('session_start', 'session_update', 'session_pause', 'session_resume', 'session_end')
$PacketChannels = @{
    session_start  = @('game_mode', 'stage_shakedown', 'route_id', 'vehicle_class_id')
    session_update = @('game_mode', 'stage_shakedown', 'route_id', 'vehicle_class_id', 'stage_current_time',
                       'stage_progress', 'stage_previous_split_time', 'stage_result_status', 'stage_result_time')
    session_pause  = @('stage_current_time')
    session_resume = @('stage_current_time')
    session_end    = @('stage_current_time', 'stage_result_status', 'stage_result_time')
}
# readme\packets.json lists these codes in capitals. The game sends them in lower case.
$FourCc = New-Object System.Collections.Hashtable ([System.StringComparer]::Ordinal)
$FourCc['sess'] = 'session_start'
$FourCc['sesu'] = 'session_update'
$FourCc['sesp'] = 'session_pause'
$FourCc['sesr'] = 'session_resume'
$FourCc['sese'] = 'session_end'

# The types the research found in a 2024 copy of readme\channels.json. inspect compares them with this PC's file.
$ExpectedTypes = @{
    packet_4cc = 'fourcc'; packet_uid = 'uint64'; game_mode = 'uint8'; stage_shakedown = 'boolean'
    route_id = 'uint16'; vehicle_class_id = 'uint16'; stage_current_time = 'float32'; stage_progress = 'float32'
    stage_previous_split_time = 'float32'; stage_result_status = 'uint8'; stage_result_time = 'float32'
}
# A boolean is taken as one byte. The game's guide says "single bit", and a packet length other than the one
# worked out here is how that would show.
$TypeSizes = @{ fourcc = 4; uint64 = 8; uint16 = 2; uint8 = 1; boolean = 1; float32 = 4 }
$TowerChannels = @('packet_uid', 'game_mode', 'stage_shakedown', 'route_id', 'vehicle_class_id', 'stage_current_time',
                   'stage_progress', 'stage_previous_split_time', 'stage_result_status', 'stage_result_time')

# ---- report ----

if (-not $ReportFolder) {
    $ReportFolder = [System.IO.Path]::Combine($env:LOCALAPPDATA, 'WrcRivalOverlay', 'telemetry-check')
}
[void][System.IO.Directory]::CreateDirectory($ReportFolder)
$ReportFile = Join-Path $ReportFolder 'report.txt'
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false

function Hide-UserFolder([string]$text) {
    $profileFolder = $env:USERPROFILE
    if ($profileFolder -and $text) {
        return $text.Replace($profileFolder, '%USERPROFILE%')
    }
    return $text
}

function Say([string]$line = '') {
    $line = Hide-UserFolder $line
    Write-Host $line
    [System.IO.File]::AppendAllText($ReportFile, $line + "`r`n", $Utf8NoBom)
}

function Stamp { return [DateTime]::Now.ToString('yyyy-MM-dd HH:mm:ss', $Invariant) }

function FileStamp { return [DateTime]::Now.ToString('yyyyMMdd-HHmmss', $Invariant) }

# ---- files ----

# Returns the text of a file, the encoding to write it back with, and that encoding's name.
function Read-TextFile([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $encoding = $Utf8NoBom
    $name = 'UTF-8, no byte order mark'
    $skip = 0
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $encoding = New-Object System.Text.UTF8Encoding $true
        $name = 'UTF-8 with byte order mark'
        $skip = 3
    } elseif ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) {
        $encoding = New-Object System.Text.UnicodeEncoding ($false, $true)
        $name = 'UTF-16 little endian with byte order mark'
        $skip = 2
    } elseif ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFE -and $bytes[1] -eq 0xFF) {
        $encoding = New-Object System.Text.UnicodeEncoding ($true, $true)
        $name = 'UTF-16 big endian with byte order mark'
        $skip = 2
    }
    $text = $encoding.GetString($bytes, $skip, $bytes.Length - $skip)
    return [pscustomobject]@{ Text = $text; Encoding = $encoding; EncodingName = $name; Length = $bytes.Length }
}

function Write-TextFile([string]$path, [string]$text, $encoding) {
    [System.IO.File]::WriteAllText($path, $text, $encoding)
}

# The config as JSON text, with the line endings and the last line of the file it replaces.
function Format-Config($config, [string]$oldText) {
    $text = Format-Json $config
    if ($oldText.EndsWith("`n")) { $text += "`n" }
    if ($oldText.Contains("`r`n")) { $text = $text.Replace("`n", "`r`n") }
    return $text
}

function Get-Sha256([string]$path) {
    return (Get-FileHash -Path $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Read-Json([string]$path) {
    return (Read-TextFile $path).Text | ConvertFrom-Json
}

function Has-Property($object, [string]$name) {
    return ($null -ne $object) -and ($object -is [System.Management.Automation.PSCustomObject]) -and ($null -ne $object.PSObject.Properties[$name])
}

# ---- JSON out ----
# ConvertTo-Json lays a file out differently in each PowerShell version. This writes four-space JSON, as the game does.

function Format-JsonString([string]$text) {
    $builder = New-Object System.Text.StringBuilder
    [void]$builder.Append('"')
    foreach ($char in $text.ToCharArray()) {
        $code = [int]$char
        if ($char -eq '"') { [void]$builder.Append('\"') }
        elseif ($char -eq '\') { [void]$builder.Append('\\') }
        elseif ($code -eq 10) { [void]$builder.Append('\n') }
        elseif ($code -eq 13) { [void]$builder.Append('\r') }
        elseif ($code -eq 9) { [void]$builder.Append('\t') }
        elseif ($code -lt 32) { [void]$builder.Append('\u' + $code.ToString('x4', $Invariant)) }
        else { [void]$builder.Append($char) }
    }
    [void]$builder.Append('"')
    return $builder.ToString()
}

function Format-Json($value, [int]$depth = 0) {
    $pad = ' ' * (4 * $depth)
    $inner = ' ' * (4 * ($depth + 1))
    if ($null -eq $value) { return 'null' }
    if ($value -is [bool]) { if ($value) { return 'true' } else { return 'false' } }
    if ($value -is [string]) { return Format-JsonString $value }
    if ($value -is [System.Management.Automation.PSCustomObject]) {
        $parts = @()
        foreach ($property in $value.PSObject.Properties) {
            $parts += $inner + (Format-JsonString $property.Name) + ': ' + (Format-Json $property.Value ($depth + 1))
        }
        if ($parts.Count -eq 0) { return '{}' }
        return "{`n" + ($parts -join ",`n") + "`n" + $pad + '}'
    }
    if ($value -is [System.Collections.IEnumerable]) {
        $parts = @()
        foreach ($item in $value) {
            $parts += $inner + (Format-Json $item ($depth + 1))
        }
        if ($parts.Count -eq 0) { return '[]' }
        return "[`n" + ($parts -join ",`n") + "`n" + $pad + ']'
    }
    if ($value -is [double] -or $value -is [single]) { return ([double]$value).ToString('R', $Invariant) }
    if ($value -is [System.IFormattable]) { return $value.ToString($null, $Invariant) }
    return Format-JsonString ([string]$value)
}

# ---- the telemetry folder ----

function Get-TelemetryFolder {
    if ($TelemetryFolder) { return $TelemetryFolder }
    $documents = [Environment]::GetFolderPath('MyDocuments')
    return [System.IO.Path]::Combine($documents, 'My Games', 'WRC', 'telemetry')
}

function Test-ProcessRunning([string]$name) {
    try {
        return $null -ne (Get-Process -Name $name -ErrorAction SilentlyContinue | Select-Object -First 1)
    } catch {
        return $false
    }
}

function Assert-GameClosed {
    if ((Test-ProcessRunning 'WRC') -and -not $Force) {
        Say 'STOPPED: the game is running. It reads config.json only when it starts, so close it first.'
        Say 'Nothing was changed.'
        exit 1
    }
}

function Format-Entry($entry) {
    $names = @('structure', 'packet', 'ip', 'port', 'frequencyHz', 'bEnabled')
    $parts = @()
    foreach ($name in $names) {
        if (Has-Property $entry $name) {
            $parts += $name + '=' + (Format-Json $entry.$name)
        } else {
            $parts += $name + '=(missing)'
        }
    }
    $extra = @($entry.PSObject.Properties | Where-Object { $names -notcontains $_.Name } | ForEach-Object { $_.Name })
    if ($extra.Count -gt 0) { $parts += 'other fields: ' + ($extra -join ', ') }
    return $parts -join '  '
}

# Callers read the list as @($config.udp.packets). A function returning it would hand back $null for an empty
# list and a bare object for a list of one.
function Test-HasPackets($config) {
    return (Has-Property $config 'udp') -and (Has-Property $config.udp 'packets')
}

function Show-Config([string]$folder) {
    $path = Join-Path $folder 'config.json'
    if (-not (Test-Path -LiteralPath $path)) {
        Say 'config.json: NOT FOUND'
        return
    }
    $file = Read-TextFile $path
    Say ("config.json: {0} bytes, {1}, SHA-256 {2}" -f $file.Length, $file.EncodingName, (Get-Sha256 $path))
    Say ('  last written ' + (Get-Item -LiteralPath $path).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss', $Invariant))
    $config = $null
    try {
        $config = $file.Text | ConvertFrom-Json
    } catch {
        Say ('  DOES NOT PARSE as JSON: ' + $_.Exception.Message)
    }
    if ($null -ne $config) {
        Say ('  top-level fields: ' + (($config.PSObject.Properties | ForEach-Object { $_.Name }) -join ', '))
        if (-not (Test-HasPackets $config)) {
            Say '  NO udp.packets list'
        } else {
            $packets = @($config.udp.packets)
            Say ("  udp.packets, {0} entries, in file order:" -f $packets.Count)
            $index = 0
            foreach ($entry in $packets) {
                $index++
                Say ("  {0,2}. {1}" -f $index, (Format-Entry $entry))
            }
            $ours = @($packets | Where-Object { $_.structure -eq $StructureId })
            Say ("  entries for '{0}': {1}" -f $StructureId, $ours.Count)
        }
    }
    Say '  ---- config.json as it is ----'
    foreach ($line in ($file.Text -split "`r?`n")) { Say ('  | ' + $line) }
    Say '  ---- end ----'

    # Compare with what install wrote, to see whether the game or another tool has rewritten it since.
    $written = Join-Path $ReportFolder 'config-after-install.json'
    if (Test-Path -LiteralPath $written) {
        if ((Get-Sha256 $written) -eq (Get-Sha256 $path)) {
            Say '  Compared with what install wrote: IDENTICAL, byte for byte.'
        } else {
            Say '  Compared with what install wrote: DIFFERENT. A copy of the current file is saved for comparing.'
        }
    }
    $copy = Join-Path $ReportFolder ('config-' + (FileStamp) + '.json')
    [System.IO.File]::Copy($path, $copy, $true)
    Say ('  copy saved as ' + (Split-Path $copy -Leaf))
}

function Show-Structure([string]$path, [switch]$Brief) {
    $name = Split-Path $path -Leaf
    try {
        $file = Read-TextFile $path
        $structure = $file.Text | ConvertFrom-Json
    } catch {
        Say ("  {0}: DOES NOT PARSE: {1}" -f $name, $_.Exception.Message)
        return
    }
    $versions = ''
    if (Has-Property $structure 'versions') { $versions = (Format-Json $structure.versions) -replace '\s+', ' ' }
    Say ("  {0}: id '{1}', {2} bytes, {3}, versions {4}" -f $name, $structure.id, $file.Length, $file.EncodingName, $versions)
    $header = @()
    if ((Has-Property $structure 'header') -and (Has-Property $structure.header 'channels')) { $header = @($structure.header.channels) }
    Say ("    header ({0}): {1}" -f $header.Count, ($header -join ', '))
    if (Has-Property $structure 'packets') {
        foreach ($packet in @($structure.packets)) {
            $channels = @($packet.channels)
            if ($Brief -and $channels.Count -gt 12) { Say ("    {0} ({1} channels)" -f $packet.id, $channels.Count) }
            else { Say ("    {0} ({1}): {2}" -f $packet.id, $channels.Count, ($channels -join ', ')) }
            $missing = @($TowerChannels | Where-Object { ($channels -notcontains $_) -and ($header -notcontains $_) })
            if ($packet.id -eq 'session_update') {
                if ($missing.Count -eq 0) { Say '      has all ten channels the tower reads' }
                else { Say ('      lacks of the tower''s ten: ' + ($missing -join ', ')) }
            }
        }
    }
}

function Show-Channels([string]$folder) {
    $path = [System.IO.Path]::Combine($folder, 'readme', 'channels.json')
    if (-not (Test-Path -LiteralPath $path)) {
        Say 'readme\channels.json: NOT FOUND'
        return
    }
    $file = Read-TextFile $path
    $data = $file.Text | ConvertFrom-Json
    $versions = ''
    if (Has-Property $data 'versions') { $versions = (Format-Json $data.versions) -replace '\s+', ' ' }
    $channels = @($data.channels)
    Say ("readme\channels.json: {0} channels, versions {1}, {2}" -f $channels.Count, $versions, $file.EncodingName)
    foreach ($name in @('packet_4cc') + $TowerChannels) {
        $channel = $channels | Where-Object { $_.id -eq $name } | Select-Object -First 1
        if ($null -eq $channel) {
            Say ("  {0,-28} MISSING" -f $name)
            continue
        }
        $verdict = 'as expected'
        if ($channel.type -ne $ExpectedTypes[$name]) { $verdict = 'EXPECTED ' + $ExpectedTypes[$name] }
        $units = ''
        if (Has-Property $channel 'units') { $units = $channel.units }
        Say ("  {0,-28} {1,-8} {2,-8} {3}" -f $name, $channel.type, $units, $verdict)
    }
    $types = @($channels | ForEach-Object { $_.type } | Sort-Object -Unique)
    Say ('  every type in the file: ' + ($types -join ', '))
}

function Show-Ids([string]$folder) {
    $path = [System.IO.Path]::Combine($folder, 'readme', 'ids.json')
    if (-not (Test-Path -LiteralPath $path)) {
        Say 'readme\ids.json: NOT FOUND'
        return
    }
    $file = Read-TextFile $path
    Say ("readme\ids.json: {0} bytes, {1}" -f $file.Length, $file.EncodingName)
    try {
        $data = $file.Text | ConvertFrom-Json
    } catch {
        Say ('  DOES NOT PARSE: ' + $_.Exception.Message)
        return
    }
    if (Has-Property $data 'versions') { Say ('  versions ' + ((Format-Json $data.versions) -replace '\s+', ' ')) }
    foreach ($table in @('game_mode', 'stage_result_status')) {
        if (Has-Property $data $table) {
            $rows = @($data.$table | ForEach-Object { '' + $_.id + '=' + $_.name })
            Say ("  {0}: {1}" -f $table, ($rows -join ', '))
        } else {
            Say ("  {0}: MISSING" -f $table)
        }
    }
    foreach ($table in @('routes', 'vehicle_classes')) {
        if (Has-Property $data $table) { Say ("  {0}: {1} rows" -f $table, @($data.$table).Count) }
        else { Say ("  {0}: MISSING" -f $table) }
    }
}

function Show-Folder {
    $folder = Get-TelemetryFolder
    Say ('Telemetry folder: ' + $folder)
    if (-not $TelemetryFolder) {
        $documents = [Environment]::GetFolderPath('MyDocuments')
        $plain = Join-Path $env:USERPROFILE 'Documents'
        if ($documents -ne $plain) { Say ('  Documents is redirected: ' + $documents) }
        else { Say '  Documents is in its usual place.' }
    }
    if (-not (Test-Path -LiteralPath $folder)) {
        Say '  NOT FOUND. Start the game once, to its first menu, and quit. Then run this again.'
        return $false
    }
    Say ("Game running: {0}. SimHub running: {1}." -f (Test-ProcessRunning 'WRC'), (Test-ProcessRunning 'SimHubWPF'))
    Say ''
    Say 'Files:'
    foreach ($item in (Get-ChildItem -LiteralPath $folder -Recurse -File | Sort-Object FullName)) {
        $relative = $item.FullName.Substring($folder.Length).TrimStart('\', '/')
        Say ("  {0,-40} {1,8} bytes  {2}" -f $relative, $item.Length, $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss', $Invariant))
    }
    Say ''
    Show-Config $folder
    Say ''
    Say 'Structures the game loads, udp\*.json:'
    $udp = Join-Path $folder 'udp'
    if (Test-Path -LiteralPath $udp) {
        foreach ($item in (Get-ChildItem -LiteralPath $udp -Filter '*.json' -File | Sort-Object Name)) { Show-Structure $item.FullName }
    } else {
        Say '  udp folder NOT FOUND'
    }
    Say ''
    Say 'The game''s reference structures, readme\udp\*.json:'
    $readmeUdp = [System.IO.Path]::Combine($folder, 'readme', 'udp')
    if (Test-Path -LiteralPath $readmeUdp) {
        foreach ($item in (Get-ChildItem -LiteralPath $readmeUdp -Filter '*.json' -File | Sort-Object Name)) { Show-Structure $item.FullName -Brief }
    } else {
        Say '  readme\udp folder NOT FOUND'
    }
    Say ''
    Show-Channels $folder
    Say ''
    $packetsFile = [System.IO.Path]::Combine($folder, 'readme', 'packets.json')
    if (Test-Path -LiteralPath $packetsFile) {
        $packetList = Read-Json $packetsFile
        $rows = @($packetList.packets | ForEach-Object { $_.id + '=' + $_.fourCC })
        Say ('readme\packets.json: ' + ($rows -join ', '))
    } else {
        Say 'readme\packets.json: NOT FOUND'
    }
    Say ''
    Show-Ids $folder
    Say ''
    $log = Join-Path $folder 'log.txt'
    if (Test-Path -LiteralPath $log) {
        $lines = @((Read-TextFile $log).Text -split "`r?`n")
        Say ("log.txt, {0} lines, written {1}:" -f $lines.Count, (Get-Item -LiteralPath $log).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss', $Invariant))
        $from = [Math]::Max(0, $lines.Count - 80)
        for ($i = $from; $i -lt $lines.Count; $i++) { Say ('  | ' + $lines[$i]) }
    } else {
        Say 'log.txt: NOT FOUND'
    }
    return $true
}

# ---- install and remove ----

function New-StructureText([string]$folder) {
    # Take the version numbers from the game's own default structure, so the file matches this build of the game.
    $schema = 1
    $data = 3
    $reference = [System.IO.Path]::Combine($folder, 'readme', 'udp', 'wrc.json')
    if (Test-Path -LiteralPath $reference) {
        try {
            $wrc = Read-Json $reference
            if ((Has-Property $wrc 'versions') -and ($wrc.versions.schema -is [int] -or $wrc.versions.schema -is [long])) { $schema = $wrc.versions.schema }
            if ((Has-Property $wrc 'versions') -and ($wrc.versions.data -is [int] -or $wrc.versions.data -is [long])) { $data = $wrc.versions.data }
        } catch {
            Say ('  could not read readme\udp\wrc.json for its versions: ' + $_.Exception.Message)
        }
    }
    $packets = @()
    foreach ($id in $PacketOrder) {
        $packets += [pscustomobject][ordered]@{ id = $id; channels = @($PacketChannels[$id]) }
    }
    $structure = [pscustomobject][ordered]@{
        versions = [pscustomobject][ordered]@{ schema = $schema; data = $data }
        id       = $StructureId
        header   = [pscustomobject][ordered]@{ channels = @($HeaderChannels) }
        packets  = $packets
    }
    return (Format-Json $structure) + "`n"
}

function Install-Check {
    $folder = Get-TelemetryFolder
    Say ('Telemetry folder: ' + $folder)
    if (-not (Test-Path -LiteralPath (Join-Path $folder 'config.json'))) {
        Say 'STOPPED: config.json not found. Start the game once, to its first menu, and quit. Nothing was changed.'
        exit 1
    }
    Assert-GameClosed
    $configPath = Join-Path $folder 'config.json'
    $file = Read-TextFile $configPath
    $config = $file.Text | ConvertFrom-Json
    if (-not (Test-HasPackets $config)) {
        Say 'STOPPED: config.json has no udp.packets list. Nothing was changed.'
        exit 1
    }
    $packets = @($config.udp.packets)

    $kept = @($packets | Where-Object { $_.structure -ne $StructureId })
    # Two programs on one port take packets from each other, so the port has to be free of other entries.
    $samePort = @($kept | Where-Object { $_.port -eq $Port -and $_.bEnabled -eq $true })
    if ($samePort.Count -gt 0 -and -not $Force) {
        $names = @($samePort | ForEach-Object { $_.structure } | Sort-Object -Unique)
        Say ("STOPPED: port {0} is already used by an enabled entry for: {1}." -f $Port, ($names -join ', '))
        Say 'Run install and listen again with -Port and a number no entry above uses. Nothing was changed.'
        exit 1
    }

    # Keep the file as it was before this script first touched it.
    $backup = Join-Path $ReportFolder 'config-before-install.json'
    if (-not (Test-Path -LiteralPath $backup)) {
        [System.IO.File]::Copy($configPath, $backup)
        Say ('Copied config.json to ' + $backup)
    } else {
        Say ('An earlier copy of config.json is kept at ' + $backup)
    }

    $udp = Join-Path $folder 'udp'
    [void][System.IO.Directory]::CreateDirectory($udp)
    $structurePath = Join-Path $udp ($StructureId + '.json')
    Write-TextFile $structurePath (New-StructureText $folder) $Utf8NoBom
    Say ('Wrote udp\' + $StructureId + '.json')

    $added = @()
    foreach ($id in $PacketOrder) {
        $rate = 0
        if ($id -eq 'session_update') { $rate = -1 }
        $added += [pscustomobject][ordered]@{
            structure = $StructureId; packet = $id; ip = '127.0.0.1'; port = $Port; frequencyHz = $rate; bEnabled = $true
        }
    }
    $config.udp.packets = @($kept + $added)
    Write-TextFile $configPath (Format-Config $config $file.Text) $file.Encoding

    # Read it back, so a file the game could not parse never gets left behind unnoticed.
    $check = Read-Json $configPath
    $ours = @(@($check.udp.packets) | Where-Object { $_.structure -eq $StructureId })
    Say ("Wrote config.json: {0} entries kept as they were, {1} added for '{2}' on port {3}." -f $kept.Count, $ours.Count, $StructureId, $Port)
    [System.IO.File]::Copy($configPath, (Join-Path $ReportFolder 'config-after-install.json'), $true)
    Say ''
    Show-Config $folder
    Say ''
    Say 'Next: start listen, then start the game. The game reads config.json only when it starts.'
}

function Remove-Check {
    $folder = Get-TelemetryFolder
    Say ('Telemetry folder: ' + $folder)
    $configPath = Join-Path $folder 'config.json'
    if (-not (Test-Path -LiteralPath $configPath)) {
        Say 'STOPPED: config.json not found. Nothing was changed.'
        exit 1
    }
    Assert-GameClosed
    $file = Read-TextFile $configPath
    $config = $file.Text | ConvertFrom-Json
    if (-not (Test-HasPackets $config)) {
        Say 'STOPPED: config.json has no udp.packets list. Nothing was changed.'
        exit 1
    }
    $packets = @($config.udp.packets)
    $kept = @($packets | Where-Object { $_.structure -ne $StructureId })
    $removed = $packets.Count - $kept.Count
    if ($removed -gt 0) {
        [System.IO.File]::Copy($configPath, (Join-Path $ReportFolder ('config-before-remove-' + (FileStamp) + '.json')), $true)
        $config.udp.packets = $kept
        Write-TextFile $configPath (Format-Config $config $file.Text) $file.Encoding
    }
    # Later runs of inspect then stop comparing with what install wrote.
    $written = Join-Path $ReportFolder 'config-after-install.json'
    if (Test-Path -LiteralPath $written) {
        Move-Item -LiteralPath $written -Destination (Join-Path $ReportFolder ('config-after-install-' + (FileStamp) + '.json')) -Force
    }
    Say ("Removed {0} entries for '{1}' from config.json. {2} entries are left." -f $removed, $StructureId, $kept.Count)
    $structurePath = [System.IO.Path]::Combine($folder, 'udp', $StructureId + '.json')
    if (Test-Path -LiteralPath $structurePath) {
        Remove-Item -LiteralPath $structurePath
        Say ('Deleted udp\' + $StructureId + '.json')
    } else {
        Say ('udp\' + $StructureId + '.json was not there.')
    }
    Say ''
    Show-Config $folder
    Say ''
    Say ('The file as it was before install is still at ' + (Join-Path $ReportFolder 'config-before-install.json'))
}

# ---- listen ----

function Get-PacketLength([string]$id) {
    $length = 0
    foreach ($channel in ($HeaderChannels + $PacketChannels[$id])) { $length += $TypeSizes[$ExpectedTypes[$channel]] }
    return $length
}

function Read-Packet([byte[]]$bytes, [string]$id) {
    $values = [ordered]@{}
    $offset = 0
    foreach ($channel in ($HeaderChannels + $PacketChannels[$id])) {
        $type = $ExpectedTypes[$channel]
        switch ($type) {
            'fourcc'  { $values[$channel] = [System.Text.Encoding]::ASCII.GetString($bytes, $offset, 4) }
            'uint64'  { $values[$channel] = [BitConverter]::ToUInt64($bytes, $offset) }
            'uint16'  { $values[$channel] = [BitConverter]::ToUInt16($bytes, $offset) }
            'uint8'   { $values[$channel] = $bytes[$offset] }
            'boolean' { $values[$channel] = $bytes[$offset] }
            'float32' { $values[$channel] = [BitConverter]::ToSingle($bytes, $offset) }
        }
        $offset += $TypeSizes[$type]
    }
    return $values
}

function Format-Values($values) {
    $parts = @()
    foreach ($key in $values.Keys) {
        $value = $values[$key]
        if ($value -is [single]) { $value = ([double]$value).ToString('0.######', $Invariant) }
        $parts += $key + '=' + $value
    }
    return $parts -join ' '
}

function Test-KeyQ([ref]$keysWork) {
    if (-not $keysWork.Value) { return $false }
    try {
        while ([Console]::KeyAvailable) {
            $key = [Console]::ReadKey($true)
            if ($key.Key -eq [ConsoleKey]::Q) { return $true }
        }
    } catch {
        # No keyboard, as when the output is piped. -Seconds is then the only way to stop.
        $keysWork.Value = $false
    }
    return $false
}

function Listen-Check {
    $endpoint = New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Loopback, $Port)
    try {
        $udp = New-Object System.Net.Sockets.UdpClient $endpoint
    } catch {
        Say ("STOPPED: could not open UDP port {0} on 127.0.0.1: {1}" -f $Port, $_.Exception.Message)
        Say 'Another program has it. Run install and listen again with -Port and another number.'
        exit 1
    }
    $capturePath = Join-Path $ReportFolder ('packets-' + (FileStamp) + '.csv')
    $capture = New-Object System.IO.StreamWriter ($capturePath, $false, $Utf8NoBom)
    $capture.WriteLine('seconds,length,hex')
    Say ("Listening on 127.0.0.1:{0}. Every packet is saved to {1}." -f $Port, (Split-Path $capturePath -Leaf))
    Say 'Expected lengths in bytes, if a boolean is one byte:'
    foreach ($id in $PacketOrder) { Say ("  {0,-15} {1}" -f $id, (Get-PacketLength $id)) }
    if ($Seconds -gt 0) { Say ("Stops by itself after {0} seconds." -f $Seconds) }
    Write-Host 'Press Q in this window to stop. Start the game now and drive a stage.'

    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $remote = New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Any, 0)
    $counts = @{}
    $firstHex = @{}
    $events = New-Object System.Collections.ArrayList
    $keysWork = $true
    $total = 0
    $updates = 0
    $firstUpdateAt = -1.0
    $lastUpdateAt = -1.0
    $lastUid = $null
    $uidBackwards = 0
    $last = $null
    $nextStatus = 1.0
    $sinceStatus = 0
    $seen = @{ game_mode = @{}; route_id = @{}; vehicle_class_id = @{}; stage_shakedown = @{} }
    $badLength = 0

    try {
        while ($true) {
            while ($udp.Available -gt 0) {
                $bytes = $udp.Receive([ref]$remote)
                $at = $clock.Elapsed.TotalSeconds
                $total++
                $hex = [BitConverter]::ToString($bytes).Replace('-', '')
                $capture.WriteLine($at.ToString('0.0000', $Invariant) + ',' + $bytes.Length + ',' + $hex)
                $code = '????'
                if ($bytes.Length -ge 4) {
                    $code = [System.Text.Encoding]::ASCII.GetString($bytes, 0, 4)
                    if (-not $FourCc.ContainsKey($code)) { $code = '????' }
                }
                $key = $code + ' ' + $bytes.Length + ' bytes'
                if (-not $counts.ContainsKey($key)) {
                    $counts[$key] = 0
                    $firstHex[$key] = $hex
                }
                $counts[$key]++
                $id = $FourCc[$code]
                if ($null -eq $id -or $bytes.Length -ne (Get-PacketLength $id)) {
                    $badLength++
                    if ($badLength -le 5) { [void]$events.Add(("{0,9:0.000}s UNEXPECTED {1}: {2}" -f $at, $key, $hex)) }
                    continue
                }
                $values = Read-Packet $bytes $id
                if ($id -ne 'session_update') {
                    $line = "{0,9:0.000}s {1}: {2}" -f $at, $id, (Format-Values $values)
                    [void]$events.Add($line)
                    Write-Host $line
                    continue
                }
                $updates++
                $sinceStatus++
                if ($firstUpdateAt -lt 0) { $firstUpdateAt = $at }
                $lastUpdateAt = $at
                $uid = $values['packet_uid']
                if ($null -ne $lastUid -and $uid -le $lastUid) { $uidBackwards++ }
                $lastUid = $uid
                foreach ($name in @('game_mode', 'route_id', 'vehicle_class_id', 'stage_shakedown')) { $seen[$name][[string]$values[$name]] = $true }
                if ($null -eq $last) {
                    [void]$events.Add(("{0,9:0.000}s first session_update: {1}" -f $at, (Format-Values $values)))
                } else {
                    if ($values['stage_previous_split_time'] -ne $last['stage_previous_split_time']) {
                        [void]$events.Add(("{0,9:0.000}s stage_previous_split_time {1} -> {2} at stage clock {3}" -f $at,
                            ([double]$last['stage_previous_split_time']).ToString('0.###', $Invariant),
                            ([double]$values['stage_previous_split_time']).ToString('0.###', $Invariant),
                            ([double]$values['stage_current_time']).ToString('0.###', $Invariant)))
                    }
                    if ($values['stage_result_status'] -ne $last['stage_result_status']) {
                        [void]$events.Add(("{0,9:0.000}s stage_result_status {1} -> {2}, stage_result_time {3}, stage clock {4}" -f $at,
                            $last['stage_result_status'], $values['stage_result_status'],
                            ([double]$values['stage_result_time']).ToString('0.###', $Invariant),
                            ([double]$values['stage_current_time']).ToString('0.###', $Invariant)))
                    }
                    if ($values['stage_current_time'] -lt $last['stage_current_time'] - 0.5) {
                        [void]$events.Add(("{0,9:0.000}s stage clock fell back {1} -> {2}" -f $at,
                            ([double]$last['stage_current_time']).ToString('0.###', $Invariant),
                            ([double]$values['stage_current_time']).ToString('0.###', $Invariant)))
                    }
                }
                $last = $values
            }
            $now = $clock.Elapsed.TotalSeconds
            if ($now -ge $nextStatus) {
                if ($sinceStatus -gt 0 -and $null -ne $last) {
                    Write-Host ("{0,6:0}s  {1,4} updates/s  clock {2,8:0.000}  progress {3,7:0.0000}  status {4}  route {5}" -f $now, $sinceStatus,
                        [double]$last['stage_current_time'], [double]$last['stage_progress'], $last['stage_result_status'], $last['route_id'])
                } elseif ([int]$now % 10 -eq 0) {
                    Write-Host ("{0,6:0}s  nothing arriving, {1} packets so far" -f $now, $total)
                }
                $sinceStatus = 0
                $nextStatus = [Math]::Floor($now) + 1.0
            }
            if ($Seconds -gt 0 -and $now -ge $Seconds) { break }
            if (Test-KeyQ ([ref]$keysWork)) { break }
            Start-Sleep -Milliseconds 5
        }
    } finally {
        $capture.Dispose()
        $udp.Close()
    }

    Say ''
    Say ("Stopped after {0:0} seconds. {1} packets in all." -f $clock.Elapsed.TotalSeconds, $total)
    if ($total -eq 0) {
        Say 'NOTHING ARRIVED. Check log.txt with inspect: the game says there whether it loaded the structure.'
        return
    }
    Say 'Packets by kind and length, with the first of each in hex:'
    foreach ($key in ($counts.Keys | Sort-Object)) {
        Say ("  {0,-18} {1,7} packets  first: {2}" -f $key, $counts[$key], $firstHex[$key])
    }
    if ($badLength -gt 0) { Say ("  {0} packets had a kind or length this script did not expect. They are in the saved file." -f $badLength) }
    if ($updates -gt 1) {
        $span = $lastUpdateAt - $firstUpdateAt
        $rate = 0.0
        if ($span -gt 0) { $rate = ($updates - 1) / $span }
        Say ("session_update: {0} packets over {1:0.0} seconds from first to last, {2:0.0} a second on average, gaps included." -f $updates, $span, $rate)
        Say ("  packet_uid went backwards or repeated {0} times." -f $uidBackwards)
        foreach ($name in @('game_mode', 'route_id', 'vehicle_class_id', 'stage_shakedown')) {
            Say ("  {0} values seen: {1}" -f $name, (($seen[$name].Keys | Sort-Object) -join ', '))
        }
        Say ('  last: ' + (Format-Values $last))
    }
    Say ("Events, {0}:" -f $events.Count)
    $shown = 0
    foreach ($line in $events) {
        if ($shown -ge 300) {
            Say '  (more in the saved file)'
            break
        }
        Say ('  ' + $line)
        $shown++
    }
}

# ---- main ----

Say ''
Say ("==== {0}  {1}  PowerShell {2}  {3} ====" -f $Mode, (Stamp), $PSVersionTable.PSVersion, [Environment]::OSVersion.VersionString)

switch ($Mode) {
    'inspect' { [void](Show-Folder) }
    'install' { Install-Check }
    'listen'  { Listen-Check }
    'remove'  { Remove-Check }
}

Say ''
Write-Host ('Report: ' + $ReportFile)
