# The janos command (janos.cmd). After install it works in any new terminal window:
#   janos status              what JanOS changed and whether each part still works
#   janos look tahoe|fast     switch the desktop look (needs WacOS)
#   janos update              install the newest JanOS release from GitHub (SHA-256 checked)
#   janos uninstall           undo JanOS
#   janos version | help
param([Parameter(Position = 0)][string]$Command = 'help', [Parameter(Position = 1)][string]$Value = '', [switch]$Yes)
. (Join-Path $PSScriptRoot 'common.ps1')
$script:AssumeYes = [bool]$Yes
$script:LogFile = Join-Path $UserDir 'install.log'

function Write-Row {
    param([string]$Name, [string]$Text, $Ok)
    $color = 'Gray'
    if ($Ok -eq $true) { $color = 'Green' } elseif ($Ok -eq $false) { $color = 'Yellow' }
    Write-Host ('  {0,-17}' -f $Name) -NoNewline
    Write-Host $Text -ForegroundColor $color
}

function Show-Status {
    $state = Read-State $UserStateFile
    $m = Read-State $MachineStateFile
    $win = Get-WindowsInfo
    Write-Host ''
    Write-Host "  JanOS $JanOSVersion on $($win.Name) (build $($win.Build))" -ForegroundColor White
    Write-Host ''
    if (-not $state.Count -and -not $m.Count) { Write-Host '  JanOS is not installed. Run install.cmd.' -ForegroundColor Yellow; return }

    if (Test-WacOS) {
        if (Get-Process WacOSShell -ErrorAction SilentlyContinue) { Write-Row 'WacOS' 'installed, running' $true }
        else { Write-Row 'WacOS' 'installed, not running (it starts at sign-in)' $false }
        Write-Row 'Look' (Get-JanOSLook) $null
        $battery = (Get-WacOSSetting 'barra_bateria_estilo') -eq 'separado'
        Write-Row 'Battery %' $(if ($battery) { 'shown beside the battery icon' } else { 'not shown' }) $battery
        $hidden = (Get-WacOSSetting 'barra_windows_ocultar_antes') -eq '1'
        Write-Row 'Windows taskbar' $(if ($hidden) { 'hidden at sign-in' } else { 'shows at sign-in' }) $hidden
        $icon = [string](Get-ItemProperty 'HKCU:\Software\Classes\Folder\DefaultIcon' -ErrorAction SilentlyContinue).'(default)'
        $mac = $icon -like '*icones-sistema*'
        Write-Row 'Mac icons' $(if ($mac) { 'on' } else { 'off' }) $mac
    } else { Write-Row 'WacOS' 'not installed (Mac desktop, look, icons need it)' $null }

    $authux = Test-AuthUX
    Write-Row 'Sign-in screen' $(if ($authux) { 'Mac style (AuthUX)' } else { 'Windows' }) $(if ($authux) { $true } else { $null })

    $guardLine = Get-Content -LiteralPath (Join-Path $MachineDir 'guard.log') -Tail 1 -ErrorAction SilentlyContinue
    $when = ''
    if ($guardLine -match '^(\S+ \S+) ') { $when = $Matches[1] }
    if ($m['BootLogo']) {
        if ($guardLine -match 'boot logo: ([^;]+)') {
            $text = $Matches[1].Trim()
            Write-Row 'Boot logo' "$text (checked $when)" ($text -notmatch 'FAILED')
        } else { Write-Row 'Boot logo' 'installed (not checked yet: restart once)' $true }
    } else { Write-Row 'Boot logo' 'not installed' $null }
    if ($m['SpinnerSet']) {
        # (a missing line is $null, and $null -notmatch gives nothing in PowerShell 5.1, so test for the line first)
        $dotsFailed = [bool]$guardLine -and ($guardLine -match 'dots: FAILED')
        Write-Row 'Spinning dots' $(if ($dotsFailed) { 'could not be kept hidden (see guard log)' } else { 'hidden' }) (-not $dotsFailed)
    }
    $hib = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power' -Name HibernateEnabled -ErrorAction SilentlyContinue).HibernateEnabled
    $boot = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -ErrorAction SilentlyContinue).HiberbootEnabled
    $fast = ($hib -eq 1 -and $boot -eq 1)
    Write-Row 'Fast Startup' $(if ($fast) { 'on' } else { 'off' }) $(if ($m['FastStartupSet']) { $fast } else { $null })
    if ($m['Guard']) { Write-Row 'Boot guard' $(if ($when) { "on, last check $when" } else { 'on' }) $true }
    if ($m['RestorePoint']) { Write-Row 'Restore point' "`"Before JanOS`", $($m['RestorePoint'])" $null }
    $inPath = @(([string][Environment]::GetEnvironmentVariable('Path', 'User')) -split ';') -contains $AppDir
    Write-Row 'janos command' $(if ($inPath) { 'ready in new terminal windows' } else { 'not on PATH' }) $inPath
    Write-Host ''
    Write-Host "  Logs: $($script:LogFile)" -ForegroundColor DarkGray
    if ($m['Guard']) { Write-Host "        $(Join-Path $MachineDir 'guard.log')" -ForegroundColor DarkGray }
    Write-Host ''
}

function Set-Look {
    param([string]$Requested)
    $look = ''
    foreach ($k in $Looks.Keys) { if ($k -eq $Requested) { $look = $k } }   # -eq ignores case: tahoe = Tahoe
    if (-not $look) { Write-Host 'Use: janos look tahoe   or   janos look fast'; exit 1 }
    if (-not (Test-WacOS)) { Write-Host 'The look is part of WacOS, which is not installed.' -ForegroundColor Yellow; exit 1 }
    $state = Read-State $UserStateFile
    Save-WacOSBefore $state @($Looks[$look].Keys)
    Save-State $state $UserStateFile
    Write-Log "Look: $look (WacOS closes and opens again)" 'Cyan'
    Stop-WacOS
    Set-WacOSSettings $Looks[$look]
    Start-WacOS
    Write-Log "Look is now $look." 'Green'
}

function Update-JanOS {
    try { $rel = Get-JanOSRelease }
    catch { Write-Log "Could not check for a JanOS update: $($_.Exception.Message)" 'Yellow'; exit 1 }
    $newer = $false
    try { $newer = [version]$rel.Version -gt [version]$JanOSVersion } catch { $newer = $rel.Version -ne $JanOSVersion }
    if (-not $newer) { Write-Log "JanOS $JanOSVersion is up to date." 'Green'; exit 0 }
    Write-Host "JanOS $($rel.Version) is available (this is $JanOSVersion)."
    if (-not (Confirm-Choice 'Update now?' $true)) { exit 0 }
    $tmp = Join-Path $env:TEMP ('janos-update-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    try {
        $zip = Join-Path $tmp $rel.Name
        Write-Log "Downloading $($rel.Name)..."
        Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $rel.Url -OutFile $zip
        if ((Get-FileSha256 $zip) -ne $rel.Sha256) { Write-Log 'The download does not match the published SHA-256. Nothing was changed.' 'Red'; exit 1 }
        Write-Log 'SHA-256 checked.' 'Green'
        Expand-Archive -LiteralPath $zip -DestinationPath (Join-Path $tmp 'pkg') -Force
        $setup = Get-ChildItem -LiteralPath (Join-Path $tmp 'pkg') -Recurse -Filter install.ps1 | Where-Object { $_.Directory.Name -eq 'src' } | Select-Object -First 1
        if (-not $setup) { Write-Log 'The package has no src\install.ps1. Nothing was changed.' 'Red'; exit 1 }
        # the same choices as last time: -Yes keeps the look, the boot picture and the parts left out
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $setup.FullName -Yes
        exit $LASTEXITCODE
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

switch ($Command.ToLower()) {
    'status' { Show-Status }
    'look' { Set-Look $Value }
    'update' { Update-JanOS }
    'uninstall' { & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $SrcDir 'uninstall.ps1'); exit $LASTEXITCODE }
    'version' { Write-Host "JanOS $JanOSVersion" }
    default {
        Write-Host "JanOS $JanOSVersion"
        Write-Host '  janos status              what JanOS changed and whether each part still works'
        Write-Host '  janos look tahoe|fast     Tahoe: Liquid Glass, newest macOS look. Fast: plain, lightest'
        Write-Host '  janos update              install the newest JanOS release from GitHub'
        Write-Host '  janos uninstall           undo JanOS'
    }
}
