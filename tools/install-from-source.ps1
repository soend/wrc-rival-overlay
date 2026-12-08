<#
.SYNOPSIS
Builds the WRC rival tower plugin from this clone and installs it into SimHub. For development only.
To use the plugin, install the zip from the GitHub releases page instead, as the README describes.

.DESCRIPTION
Run it with SimHub closed. It pulls the latest code, builds the plugin in release mode against the SimHub files in
lib\simhub, copying any that are missing from the SimHub folder, and copies the plugin's files into the SimHub folder. It finds that folder itself; -SimHubPath overrides it.

.PARAMETER SimHubPath
The SimHub folder, the one holding SimHubWPF.exe. Leave it out to have the script look for it.

.PARAMETER NoPull
Build what is in this folder now, without pulling first.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\install-from-source.ps1

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\install-from-source.ps1 -SimHubPath "D:\Games\SimHub"
#>
[CmdletBinding()]
param(
    [string]$SimHubPath,
    [switch]$NoPull
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

# This script lives in tools\, one level below the repo root.
$repo = Split-Path -Parent $PSScriptRoot
# Copied into the SimHub folder. Newtonsoft.Json and SimHub's own assemblies are SimHub's and stay as they are.
$pluginFiles = @(
    'WrcRivalOverlay.Plugin.dll', 'WrcRivalOverlay.Plugin.pdb',
    'WrcRivalOverlay.Host.dll', 'WrcRivalOverlay.Host.pdb',
    'WrcRivalOverlay.Core.dll', 'WrcRivalOverlay.Core.pdb',
    'WrcRivalOverlay.Web.dll', 'WrcRivalOverlay.Web.pdb'
)

function PathOf([string[]]$parts) { [IO.Path]::Combine([string[]]$parts) }

function Stop-Install([string]$message) {
    Write-Host ''
    Write-Host $message -ForegroundColor Red
    Write-Host 'Nothing was copied into SimHub.' -ForegroundColor Red
    exit 1
}

function Test-SimHubFolder([string]$folder) {
    $folder -and (Test-Path -LiteralPath (PathOf @($folder, 'SimHubWPF.exe')) -PathType Leaf)
}

function Find-SimHub {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($env:SIMHUB_INSTALL_PATH) { $candidates.Add($env:SIMHUB_INSTALL_PATH) }
    if ([Environment]::OSVersion.Platform -eq 'Win32NT') {
        $keys = @(
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
        )
        foreach ($entry in Get-ItemProperty -Path $keys -ErrorAction SilentlyContinue) {
            $name = $entry.PSObject.Properties['DisplayName']
            if (-not $name -or $name.Value -notlike 'SimHub*') { continue }
            $location = $entry.PSObject.Properties['InstallLocation']
            if ($location -and $location.Value) { $candidates.Add($location.Value.Trim('"')) }
            $icon = $entry.PSObject.Properties['DisplayIcon']
            if ($icon -and $icon.Value) { $candidates.Add((Split-Path -Parent ($icon.Value -replace ',\d+$', '').Trim('"'))) }
        }
        foreach ($root in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
            if ($root) { $candidates.Add((PathOf @($root, 'SimHub'))) }
        }
    }
    foreach ($candidate in $candidates) {
        if (Test-SimHubFolder $candidate) { return (Resolve-Path -LiteralPath $candidate).Path }
    }
    return $null
}

function Get-AssemblyVersion([string]$path) {
    try { [Reflection.AssemblyName]::GetAssemblyName($path).Version } catch { $null }
}

function Invoke-Native([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { Stop-Install "$what failed with exit code $LASTEXITCODE. See the output above." }
}

# 1. SimHub must be closed, or Windows keeps the old plugin files locked.
if (Get-Process -Name 'SimHubWPF' -ErrorAction SilentlyContinue) {
    Stop-Install 'SimHub is running. Close it, including from the tray icon, and run this script again.'
}

# 2. The SimHub folder.
if ($SimHubPath) {
    if (-not (Test-SimHubFolder $SimHubPath)) { Stop-Install "There is no SimHubWPF.exe in $SimHubPath." }
    $simHub = (Resolve-Path -LiteralPath $SimHubPath).Path
}
else {
    $simHub = Find-SimHub
    if (-not $simHub) {
        Stop-Install 'Could not find the SimHub folder. Run the script again with -SimHubPath "<the folder holding SimHubWPF.exe>".'
    }
}
Write-Host "SimHub folder: $simHub"

foreach ($tool in 'git', 'dotnet') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { Stop-Install "$tool is not installed or not on PATH." }
}

# 3. The latest code.
if ($NoPull) {
    Write-Host 'Skipping git pull.'
}
else {
    Write-Host 'Pulling the latest code.'
    Invoke-Native 'git pull' { git -C $repo pull --ff-only }
}

# 4. The plugin builds against the SimHub files in lib\simhub. They are SimHub's and not in the repo, so take any that
# are missing from this SimHub. Say so if files already there come from a different build.
$libSimHub = PathOf @($repo, 'lib', 'simhub')
foreach ($file in 'SimHub.Plugins.dll', 'GameReaderCommon.dll', 'SimHub.Logging.dll', 'log4net.dll',
                  'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll') {
    $target = PathOf @($libSimHub, $file)
    if (Test-Path -LiteralPath $target -PathType Leaf) { continue }
    $source = PathOf @($simHub, $file)
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { Stop-Install "There is no $file in $simHub to build against." }
    Copy-Item -LiteralPath $source -Destination $target
    Write-Host "Copied $file from SimHub into lib\simhub."
}
$committed = Get-AssemblyVersion (PathOf @($repo, 'lib', 'simhub', 'SimHub.Plugins.dll'))
$installed = Get-AssemblyVersion (PathOf @($simHub, 'SimHub.Plugins.dll'))
if (-not $installed) {
    Write-Warning "Could not read the version of SimHub.Plugins.dll in $simHub."
}
elseif ($installed -ne $committed) {
    Write-Warning ("This SimHub's SimHub.Plugins.dll is $installed, but the plugin is built against $committed from " +
        'SimHub 9.13.8. It will probably still load. If SimHub does not show the plugin, or logs an error about it, ' +
        'the files in lib\simhub need replacing with the ones from this SimHub folder.')
}
# The sign-in window compiles against the WebView2 files in lib\simhub and loads SimHub's copies. .NET Framework will
# not load a different version of a strong-named assembly, so a mismatch breaks the window but nothing else.
foreach ($webView in 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll') {
    $wanted = Get-AssemblyVersion (PathOf @($repo, 'lib', 'simhub', $webView))
    $present = Get-AssemblyVersion (PathOf @($simHub, $webView))
    if (-not $present) {
        Write-Warning "There is no readable $webView in $simHub. The Sign in to RaceNet window will not work."
    }
    elseif ($present -ne $wanted) {
        Write-Warning ("This SimHub's $webView is $present, but the plugin is built against $wanted. The Sign in to RaceNet " +
            'window will probably fail to load. Replace the file in lib\simhub with this ' +
            "SimHub's copy and run the script again.")
    }
}
$loaders = @(Get-ChildItem -LiteralPath $simHub -Filter 'WebView2Loader.dll' -Recurse -Depth 3 -ErrorAction SilentlyContinue)
if ($loaders.Count -eq 0) {
    Write-Warning "There is no WebView2Loader.dll under $simHub. The Sign in to RaceNet window will not work."
}
if ([Environment]::OSVersion.Platform -eq 'Win32NT') {
    # The Evergreen WebView2 runtime registers its version under this client id, per machine or per user.
    $runtimeKeys = @(
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
        'HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
        'HKCU:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
    )
    $runtime = Get-ItemProperty -Path $runtimeKeys -Name pv -ErrorAction SilentlyContinue |
        Where-Object { $_.pv -and $_.pv -ne '0.0.0.0' } | Select-Object -First 1
    if ($runtime) {
        Write-Host "WebView2 runtime: $($runtime.pv)"
    }
    else {
        Write-Warning ('Could not find the WebView2 runtime. The Sign in to RaceNet window needs it: install the Evergreen ' +
            'runtime from https://go.microsoft.com/fwlink/p/?LinkId=2124703.')
    }
}
# The core needs Newtonsoft.Json 13.0.1 or later and uses SimHub's copy.
$jsonFile = PathOf @($simHub, 'Newtonsoft.Json.dll')
if (Test-Path -LiteralPath $jsonFile -PathType Leaf) {
    $jsonVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($jsonFile).FileVersion
    if ($jsonVersion -match '^(\d+\.\d+\.\d+)' -and [version]$Matches[1] -lt [version]'13.0.1') {
        Write-Warning "SimHub's Newtonsoft.Json.dll is $jsonVersion. The plugin needs 13.0.1 or later."
    }
}
else {
    Write-Warning "There is no Newtonsoft.Json.dll in $simHub. The plugin needs SimHub's copy."
}

# 5. Build.
$project = PathOf @($repo, 'src', 'WrcRivalOverlay.Plugin', 'WrcRivalOverlay.Plugin.csproj')
Write-Host 'Building the plugin.'
Invoke-Native 'The build' { dotnet build $project -c Release --nologo -v minimal }
$output = PathOf @($repo, 'src', 'WrcRivalOverlay.Plugin', 'bin', 'Release', 'net48')

# 6. Copy.
foreach ($file in $pluginFiles) {
    $source = PathOf @($output, $file)
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { Stop-Install "The build did not produce $file." }
}
try {
    foreach ($file in $pluginFiles) {
        Copy-Item -LiteralPath (PathOf @($output, $file)) -Destination (PathOf @($simHub, $file)) -Force
    }
}
catch {
    Write-Host ''
    Write-Host "Copying into $simHub failed: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "If Windows refused access, run this script again from a PowerShell window opened with 'Run as administrator'." -ForegroundColor Red
    Write-Host 'Some plugin files may already be the new ones. Run the script again before starting SimHub.' -ForegroundColor Red
    exit 1
}

$commit = (git -C $repo rev-parse --short=12 HEAD)
if (git -C $repo status --porcelain --untracked-files=no) { $commit += '+changes' }
Write-Host ''
Write-Host "Installed the plugin built from commit $commit into $simHub." -ForegroundColor Green
Write-Host 'Start SimHub. The first time, SimHub asks whether to enable "WRC rival tower": say yes.'
Write-Host 'Its screen is "WRC rival tower" in the left menu. The installed version shown there should match the commit above.'
