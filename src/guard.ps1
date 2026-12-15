# JanOS boot guard. The installer copies it to C:\ProgramData\JanOS (only administrators can write there) and runs
# it as SYSTEM at every startup and sign-in (task "JanOS Boot Guard"). Big Windows updates can put Windows Boot
# Manager back in front of the boot logo, remove the logo's boot entry, or clear the "no spinning dots" setting:
# this puts them back. It is self-contained on purpose: it reads only files in its own folder.
# Works on Windows 10 and 11 (Windows PowerShell 5.1). Plain ASCII.
$ErrorActionPreference = 'Continue'
$dir = $PSScriptRoot
$log = Join-Path $dir 'guard.log'
$stateFile = Join-Path $dir 'state.json'

function Write-GuardLog([string]$Message) {
    Add-Content -LiteralPath $log -Value ('{0} {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8
}

# bcdedit prints its field names in the language of Windows, so only {GUIDs} and the word HackBGRT are read here.
function Get-HackBGRTEntry {
    $text = (& bcdedit.exe /enum firmware 2>$null) -join "`n"
    foreach ($block in ($text -split "`n\s*`n")) {
        if ($block -match '(?m)\sHackBGRT\s*$' -and $block -match '\{[0-9a-fA-F-]{36}\}') { return $Matches[0] }
    }
    return $null
}

function Get-FirstBootEntry {
    $ids = [regex]::Matches(((& bcdedit.exe /enum '{fwbootmgr}' 2>$null) -join "`n"), '\{[^}]+\}') | ForEach-Object { $_.Value }
    if (@($ids).Count -ge 2) { return @($ids)[1] }   # [0] is {fwbootmgr} itself, [1] the first one in its display order
    return $null
}

if (-not (Test-Path -LiteralPath $stateFile)) { exit 0 }
$state = Get-Content -LiteralPath $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json
$notes = @()

if ($state.BootLogo -and $state.HackBGRTSetup -and (Test-Path -LiteralPath $state.HackBGRTSetup)) {
    $id = Get-HackBGRTEntry
    if (-not $id) {
        $setup = [string]$state.HackBGRTSetup
        $p = Start-Process -FilePath $setup -ArgumentList 'batch install enable-bcdedit' -WorkingDirectory (Split-Path -Parent $setup) -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode) { $notes += "boot logo: entry was gone, reinstall FAILED (code $($p.ExitCode))" }
        else { $notes += 'boot logo: entry was gone, reinstalled' }
    } elseif ((Get-FirstBootEntry) -ne $id) {
        & bcdedit.exe /set '{fwbootmgr}' displayorder $id /addfirst | Out-Null
        if ($LASTEXITCODE) { $notes += "boot logo: Windows was first, moving the logo back FAILED (bcdedit $LASTEXITCODE)" }
        else { $notes += 'boot logo: Windows was first, logo moved back to first' }
    } else { $notes += 'boot logo: OK' }
}

if ($state.SpinnerSet) {
    # Setting it again is harmless and avoids reading the value back in the language of Windows.
    & bcdedit.exe /set '{globalsettings}' custom:16000069 true | Out-Null
    if ($LASTEXITCODE) { $notes += "dots: FAILED to keep them hidden (bcdedit $LASTEXITCODE)" } else { $notes += 'dots: hidden' }
}

if ($notes.Count) { Write-GuardLog ($notes -join '; ') }
# keep the log small
$lines = @(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue)
if ($lines.Count -gt 300) { $lines | Select-Object -Last 200 | Set-Content -LiteralPath $log -Encoding UTF8 }
