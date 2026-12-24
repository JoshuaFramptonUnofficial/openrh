<#
.SYNOPSIS
    Cleanly enables, disables, or checks OpenRH in the game folder without deleting files.
.DESCRIPTION
    Toggles the proxy DLL between winhttp.dll (OpenRH enabled) and winhttp.dll.disabled
    (100% vanilla launch, e.g. for vanilla testing or Frida inspection).
    Refuses to make changes while War of the Worlds.exe is running.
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

if ($hasActive -and $hasDisabled) {
    $state = "CONFLICT"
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
        "DISABLED"      { Write-Output "Proxy file:    $DisabledProxyName (100% vanilla launch)" }
        "CONFLICT"      { Write-Warning "Both $ActiveProxyName and $DisabledProxyName exist! Resolve manually before toggling."; exit 1 }
        "NOT_INSTALLED" { Write-Output "Proxy file:    none (OpenRH is not installed in this folder)" }
    }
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

if ($state -eq "NOT_INSTALLED") {
    Write-Error "OpenRH is not installed in '$resolvedDir' (neither '$ActiveProxyName' nor '$DisabledProxyName' found)."
    exit 1
}

if ($Action -eq "off") {
    if ($state -eq "DISABLED") {
        Write-Output "OpenRH is already DISABLED ($DisabledProxyName present — 100% vanilla launch)."
        exit 0
    }

    Move-Item -LiteralPath $activePath -Destination $disabledPath
    Write-Output "OpenRH DISABLED: renamed $ActiveProxyName -> $DisabledProxyName"
    Write-Output "The game will now launch 100% vanilla (no code loader attached)."
    exit 0
}

if ($Action -eq "on") {
    if ($state -eq "ENABLED") {
        Write-Output "OpenRH is already ENABLED ($ActiveProxyName present)."
        exit 0
    }

    Move-Item -LiteralPath $disabledPath -Destination $activePath
    Write-Output "OpenRH ENABLED: renamed $DisabledProxyName -> $ActiveProxyName"
    Write-Output "OpenRH will load on next game launch."
    exit 0
}
