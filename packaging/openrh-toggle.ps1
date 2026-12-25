<#
.SYNOPSIS
    Cleanly enables, disables, or checks OpenRH in the game folder without deleting files.
.DESCRIPTION
    Toggles the proxy DLL between winhttp.dll (OpenRH enabled) and winhttp.dll.disabled
    (100% vanilla launch, e.g. for vanilla testing or Frida inspection).
    Refuses to make changes while War of the Worlds.exe is running.
    Also reports other MelonLoader proxy DLLs, which it never renames or deletes.
.EXAMPLE
    .\openrh-toggle.ps1 status
    .\openrh-toggle.ps1 off
    .\openrh-toggle.ps1 on
    .\openrh-toggle.ps1 off -GameDir "C:\Program Files (x86)\Steam\steamapps\common\The War of the Worlds Red Horizon"
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet("on", "off", "status")]
    [string]$Action = "status",

    [Parameter(Position = 1)]
    [string]$GameDir = ""
)

$ErrorActionPreference = "Stop"

$DefaultSteamGameDir = "C:\Program Files (x86)\Steam\steamapps\common\The War of the Worlds Red Horizon"
$GameExeName = "War of the Worlds.exe"
$GameProcessName = "War of the Worlds"
$ActiveProxyName = "winhttp.dll"
$DisabledProxyName = "winhttp.dll.disabled"

# Every system DLL whose exports the pinned MelonLoader v0.7.5 bootstrap forwards, so each is a name
# it can be installed under. psapi.dll comes from its changelog (older versions).
$OtherProxyNames = @(
    "version.dll", "winmm.dll", "msacm32.dll", "dinput.dll", "dinput8.dll", "dsound.dll", "ddraw.dll",
    "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "psapi.dll"
)

function Resolve-GameDirectory {
    param([string]$Requested)

    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        return (Resolve-Path -LiteralPath $Requested).Path
    }

    # If run from inside <GameDir>\OpenRH\openrh-toggle.ps1, use its parent folder.
    $scriptParent = Split-Path -Parent $PSCommandPath
    $parentOfParent = Split-Path -Parent $scriptParent
    if ($parentOfParent -and (Test-Path -LiteralPath (Join-Path $parentOfParent $GameExeName))) {
        return $parentOfParent
    }

    if (Test-Path -LiteralPath (Join-Path $DefaultSteamGameDir $GameExeName)) {
        return $DefaultSteamGameDir
    }

    throw "Game folder not found. Pass -GameDir '<path containing $GameExeName>'."
}

function Test-GameRunning {
    $procs = Get-Process -Name $GameProcessName -ErrorAction SilentlyContinue
    return ($null -ne $procs -and $procs.Count -gt 0)
}

# These names are also used by other tools, so the file has to name MelonLoader itself.
function Test-MelonLoaderProxy {
    param([string]$Path)

    $latin1 = [System.Text.Encoding]::GetEncoding(28591)
    $text = $latin1.GetString([System.IO.File]::ReadAllBytes($Path))
    $wide = $latin1.GetString([System.Text.Encoding]::Unicode.GetBytes("MelonLoader"))
    return ($text.Contains("MelonLoader") -or $text.Contains($wide))
}

try {
    $resolvedDir = Resolve-GameDirectory -Requested $GameDir
}
catch {
    Write-Error $_.Exception.Message
    exit 1
}

if (-not (Test-Path -LiteralPath (Join-Path $resolvedDir $GameExeName))) {
    Write-Error "Invalid game folder (missing '$GameExeName'): $resolvedDir"
    exit 1
}

$activePath = Join-Path $resolvedDir $ActiveProxyName
$disabledPath = Join-Path $resolvedDir $DisabledProxyName

$hasActive = Test-Path -LiteralPath $activePath
$hasDisabled = Test-Path -LiteralPath $disabledPath
$isRunning = Test-GameRunning

# Only OpenRH's own proxy may be renamed; other loaders also use the name winhttp.dll.
$foreignProxy = $null
if ($hasActive -and -not (Test-MelonLoaderProxy $activePath)) {
    $foreignProxy = $ActiveProxyName
}
elseif ($hasDisabled -and -not $hasActive -and -not (Test-MelonLoaderProxy $disabledPath)) {
    $foreignProxy = $DisabledProxyName
}

$otherLoaders = @()
$unknownProxies = @()
foreach ($name in $OtherProxyNames) {
    $path = Join-Path $resolvedDir $name
    if (Test-Path -LiteralPath $path) {
        if (Test-MelonLoaderProxy $path) { $otherLoaders += $name } else { $unknownProxies += $name }
    }
}
$otherLoaderText = $otherLoaders -join ", "

function Write-OtherLoaderWarning {
    if ($otherLoaders.Count -gt 0) {
        Write-Warning "$otherLoaderText also loads MelonLoader and was not installed by OpenRH. The game will NOT launch vanilla while it is there, and OpenRH may still load through it. Remove it with whatever installed it."
    }
    if ($unknownProxies.Count -gt 0) {
        Write-Warning "$($unknownProxies -join ', ') is not MelonLoader, but may belong to another mod tool."
    }
}

if ($hasActive -and $hasDisabled) {
    $state = "CONFLICT"
}
elseif ($foreignProxy) {
    $state = "NOT_INSTALLED"
}
elseif ($hasActive) {
    $state = "ENABLED"
}
elseif ($hasDisabled) {
    $state = "DISABLED"
}
else {
    $state = "NOT_INSTALLED"
}

if ($Action -eq "status") {
    Write-Output "OpenRH status: $state"
    Write-Output "Game folder:   $resolvedDir"
    Write-Output "Game running:  $(if ($isRunning) { 'YES (close the game before toggling)' } else { 'no' })"
    switch ($state) {
        "ENABLED"       { Write-Output "Proxy file:    $ActiveProxyName (OpenRH active on launch)" }
        "DISABLED"      { Write-Output "Proxy file:    $DisabledProxyName (OpenRH's own loader is off)" }
        "CONFLICT"      { Write-Warning "Both $ActiveProxyName and $DisabledProxyName exist! Resolve manually before toggling." }
        "NOT_INSTALLED" {
            if ($foreignProxy) { Write-Output "Proxy file:    $foreignProxy is not OpenRH's and will not be touched (OpenRH is not installed in this folder)" }
            else { Write-Output "Proxy file:    none (OpenRH is not installed in this folder)" }
        }
    }
    Write-OtherLoaderWarning
    if ($state -eq "CONFLICT") { exit 1 }
    exit 0
}

if ($isRunning) {
    Write-Error "Refusing to toggle OpenRH while '$GameExeName' is running. Close the game first."
    exit 1
}

if ($state -eq "CONFLICT") {
    Write-Error "Both '$ActiveProxyName' and '$DisabledProxyName' exist in '$resolvedDir'. Refusing to overwrite either file."
    exit 1
}

if ($foreignProxy) {
    Write-Error "'$foreignProxy' in '$resolvedDir' is not OpenRH's loader. Refusing to touch it."
    exit 1
}

if ($state -eq "NOT_INSTALLED") {
    Write-Error "OpenRH is not installed in '$resolvedDir' (neither '$ActiveProxyName' nor '$DisabledProxyName' found)."
    exit 1
}

if ($Action -eq "off") {
    if ($state -eq "DISABLED") {
        Write-Output "OpenRH is already DISABLED ($DisabledProxyName present)."
        Write-OtherLoaderWarning
        exit 0
    }

    Move-Item -LiteralPath $activePath -Destination $disabledPath
    Write-Output "OpenRH DISABLED: renamed $ActiveProxyName -> $DisabledProxyName"
    if ($otherLoaders.Count -eq 0) {
        Write-Output "The game will now launch without a MelonLoader-based code loader."
    }
    Write-OtherLoaderWarning
    exit 0
}

if ($Action -eq "on") {
    if ($state -eq "ENABLED") {
        Write-Output "OpenRH is already ENABLED ($ActiveProxyName present)."
        Write-OtherLoaderWarning
        exit 0
    }

    if ($otherLoaders.Count -gt 0) {
        Write-Error "$otherLoaderText already loads MelonLoader and was not installed by OpenRH. Enabling OpenRH would load it twice, so nothing was changed. Remove that loader first."
        exit 1
    }

    Move-Item -LiteralPath $disabledPath -Destination $activePath
    Write-Output "OpenRH ENABLED: renamed $DisabledProxyName -> $ActiveProxyName"
    Write-Output "OpenRH will load on next game launch."
    Write-OtherLoaderWarning
    exit 0
}
