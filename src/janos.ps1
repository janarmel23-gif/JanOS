# The janos command (janos.cmd). After install it works in any new terminal window. "janos help" lists everything.
param([Parameter(Position = 0)][string]$Command = 'help', [Parameter(Position = 1)][string]$Value = '', [Parameter(Position = 2)][string]$Value2 = '',
    [Parameter(Position = 3)][string]$Value3 = '', [switch]$Yes, [switch]$Notify, [switch]$Quiet, [switch]$Progress, [switch]$DryRun)
. (Join-Path $PSScriptRoot 'common.ps1')
. (Join-Path $PSScriptRoot 'images.ps1')
. (Join-Path $PSScriptRoot 'features.ps1')
. (Join-Path $PSScriptRoot 'protect.ps1')
$script:AssumeYes = [bool]$Yes -or [bool]$Notify
$script:DryRunMode = [bool]$DryRun
New-Item -ItemType Directory -Force $UserDir | Out-Null
$script:LogFile = Join-Path $UserDir 'install.log'

function Show-Status {
    $state = Read-State $UserStateFile
    $m = Read-State $MachineStateFile
    $win = Get-WindowsInfo
    Write-Host ''
    Write-Host "  JanOS $JanOSVersion on $($win.Name) (build $($win.Build))" -ForegroundColor White
    Write-Host ''
    if (-not $state.Count -and -not $m.Count) { Write-Host '  JanOS is not installed. Run install.cmd.' -ForegroundColor Yellow; return }

    $janosDesk = (Get-DesktopChoice) -eq 'janos'
    if ($janosDesk) {
        if (Test-JanOSDesktopRunning) { Write-Row 'JanOS Desktop' 'on, running (menu bar and Dock; janos desktop mac switches back)' $true }
        else { Write-Row 'JanOS Desktop' 'on, not running (janos doctor starts it)' $false }
    }
    if (Test-MacDesktop) {
        if ($janosDesk) { Write-Row 'Mac desktop' 'installed, not used (JanOS Desktop is the desktop)' $null }
        elseif (Test-MacDesktopRunning) { Write-Row 'Mac desktop' 'installed, running' $true }
        elseif (-not (Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue)) { Write-Row 'Mac desktop' 'installed, not running, and it does not start at sign-in (janos doctor fixes it)' $false }
        else { Write-Row 'Mac desktop' 'installed, not running (it starts at sign-in)' $false }
        if (-not (Test-LookSet)) { Write-Row 'Look' "the desktop's own default (not set: janos look fast is the lightest)" $false }
        else { Write-Row 'Look' ((Get-JanOSLook) + $(if ($state['LookAuto']) { " (automatic: Fast on battery, $(if ($state['LookPlugged']) { $state['LookPlugged'] } else { 'Tahoe' }) plugged in)" } else { '' })) $null }
        $battery = (Get-DesktopSetting 'barra_bateria_estilo') -eq 'separado'
        Write-Row 'Battery %' $(if ($battery) { 'shown beside the battery icon' } else { 'not shown' }) $battery
        $hidden = (Get-DesktopSetting 'barra_windows_ocultar_antes') -eq '1'
        Write-Row 'Windows taskbar' $(if ($hidden) { 'hidden at sign-in' } else { 'shows at sign-in' }) $hidden
        $icon = [string](Get-ItemProperty 'HKCU:\Software\Classes\Folder\DefaultIcon' -ErrorAction SilentlyContinue).'(default)'
        $mac = $icon -like '*icones-sistema*'
        Write-Row 'Mac icons' $(if ($mac) { 'on' } else { 'off' }) $mac
    } else { Write-Row 'Mac desktop' 'not installed (the look and icons need it)' $null }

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
    $mode = 'Windows default'
    if ($state['AppearanceAuto']) { $mode = "auto: light at $($state['AppearanceAuto'].Light), dark at $($state['AppearanceAuto'].Dark)" }
    elseif ($state['Appearance']) { $mode = ([string]$state['Appearance']).ToLower() }
    Write-Row 'Appearance' "$mode (now $((Get-WindowsAppearance).ToLower()))" $null
    if ($state['MacKeys']) { $k = Test-MacKeysInPlace; Write-Row 'Mac shortcuts' $(if ($k) { 'on (PowerToys)' } else { 'missing: run janos doctor' }) $k }
    else { Write-Row 'Mac shortcuts' 'off (janos keys mac)' $null }
    Write-Row 'Startup sound' $(if ($state['StartupSound']) { 'on' } else { 'off' }) $null
    Write-Row 'Update notice' $(if ($state['UpdateNotice']) { 'on (at sign-in and daily)' } else { 'off (janos update notify on)' }) $null
    Write-Row 'Optimize' $(if ($state['Optimize']) { 'on' } else { 'off (janos optimize on)' }) $null
    $wc = @($state['Watches'] | Where-Object { $_ }).Count
    if ($wc) { Write-Row 'Watched pages' "$wc (janos watch list)" $null }
    Write-Row 'JanOS Protect' $(if ($state['Protect']) { if (Test-ProtectWatchRunning) { 'on' } else { 'on, not running now' } } else { 'off (janos protect on)' }) $(if ($state['Protect']) { Test-ProtectWatchRunning } else { $null })
    $inPath = @(([string][Environment]::GetEnvironmentVariable('Path', 'User')) -split ';') -contains $AppDir
    Write-Row 'janos command' $(if ($inPath) { 'ready in new terminal windows' } else { 'not on PATH' }) $inPath
    Write-Host ''
    Write-Host "  Logs: $($script:LogFile)" -ForegroundColor DarkGray
    if ($m['Guard']) { Write-Host "        $(Join-Path $MachineDir 'guard.log')" -ForegroundColor DarkGray }
    Write-Host ''
}

# janos update (and the JanOS Update shortcut): the installed version, the newest release on GitHub, and the update.
function Update-JanOS {
    $state = Read-State $UserStateFile
    Write-Host ''
    Write-Host '  JanOS Update' -ForegroundColor Cyan
    Write-Host ('  Installed version   {0}' -f $JanOSVersion)
    try { $rel = Get-JanOSRelease }
    catch {
        Write-Host '  Latest version      (could not reach GitHub)'
        Write-Log "Could not check for a JanOS update: $($_.Exception.Message)" 'Yellow'; return 1
    }
    $when = if ($rel.Published) { ' ({0})' -f $rel.Published.ToString('yyyy-MM-dd HH:mm') } else { '' }
    Write-Host ('  Latest version      {0}{1}   github.com/{2}' -f $rel.Version, $when, $JanOSRepo)
    # the Mac desktop: JanOS installs its official releases (its own update check is off), then puts JanOS's settings back
    $deskNewer = $false
    if ((Get-DesktopChoice) -eq 'janos') {
        # JanOS Desktop is part of JanOS: built from this version, so the JanOS update above updates it too
        Write-Host ('  JanOS Desktop       built from JanOS {0}, updates with JanOS   {1}' -f $JanOSVersion, $(if (Test-JanOSDesktopRunning) { 'running' } else { 'not running (janos doctor)' }))
        if (Test-MacDesktop) { Write-Host ('  Mac desktop         {0}, not used and not updated (janos desktop mac switches back)' -f $(if (Get-MacDesktopBuild) { Get-MacDesktopBuild } else { '?' })) }
    } elseif (Test-MacDesktop) {
        $have = Get-MacDesktopBuild
        $d = Get-MacDesktopRelease
        $latest = if ($d) { $d.Tag } else { '(could not reach its project)' }
        Write-Host ('  Mac desktop         {0}, latest {1}   official release by renzyxx, installed by JanOS' -f $(if ($have) { $have } else { '?' }), $latest)
        $deskNewer = $d -and (Test-NewerBuild $d.Tag $have)
    }
    Write-Host ('  Notify me           {0}' -f $(if ($state['UpdateNotice']) { 'on, at sign-in and every day (janos update notify off)' } else { 'off (janos update notify on)' }))
    Write-Host ''
    $janosNewer = Test-NewerVersion $rel.Version $JanOSVersion
    if (-not $janosNewer -and -not $deskNewer) { Write-Log "JanOS $JanOSVersion$(if ((Get-DesktopChoice) -eq 'janos') { ' and JanOS Desktop are' } elseif (Test-MacDesktop) { ' and the Mac desktop are' } else { ' is' }) up to date." 'Green'; return 0 }
    if ($janosNewer) { Write-Host "JanOS $($rel.Version) is available (this is $JanOSVersion)." -ForegroundColor Yellow }
    if ($deskNewer) { Write-Host "Mac desktop $($d.Tag) is available (this is $have). JanOS installs it and puts its settings back." -ForegroundColor Yellow }
    if (-not (Confirm-Choice 'Update now?' $true)) { return 0 }
    $more = @('-Yes')
    if ($deskNewer) { $more += '-UpdateDesktop' }
    if (-not $janosNewer) {
        # only the desktop: this JanOS's own installer, with the same choices as last time
        $p = Start-Process powershell.exe -ArgumentList (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f (Join-Path $SrcDir 'install.ps1'))) + $more) -NoNewWindow -Wait -PassThru
        return [int]$p.ExitCode
    }
    $tmp = Join-Path $env:TEMP ('janos-update-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    try {
        $zip = Join-Path $tmp $rel.Name
        Write-Log "Downloading $($rel.Name)..."
        Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $rel.Url -OutFile $zip
        if ((Get-FileSha256 $zip) -ne $rel.Sha256) { Write-Log 'The download does not match the published SHA-256. Nothing was changed.' 'Red'; return 1 }
        Write-Log 'SHA-256 checked.' 'Green'
        Expand-Archive -LiteralPath $zip -DestinationPath (Join-Path $tmp 'pkg') -Force
        $setup = Get-ChildItem -LiteralPath (Join-Path $tmp 'pkg') -Recurse -Filter install.ps1 | Where-Object { $_.Directory.Name -eq 'src' } | Select-Object -First 1
        if (-not $setup) { Write-Log 'The package has no src\install.ps1. Nothing was changed.' 'Red'; return 1 }
        # the same choices as last time: -Yes keeps the look, the boot picture, the parts left out and the language.
        # It writes straight to this window (not through a pipe, which would garble letters outside English) and its
        # output stays out of this function's result (the exit code).
        $p = Start-Process powershell.exe -ArgumentList (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $setup.FullName)) + $more) -NoNewWindow -Wait -PassThru
        return [int]$p.ExitCode
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

function Show-Help {
    Write-Host "JanOS $JanOSVersion"
    Write-Host '  janos status                       what JanOS changed and whether each part still works'
    Write-Host '  janos doctor                       find what broke and fix it'
    Write-Host '  janos report                       a zip of the logs for a bug report (on your Desktop)'
    Write-Host '  janos look goldengate|tahoe|fast|auto   desktop look; goldengate = macOS 27; auto = Fast on battery'
    Write-Host '  janos glass clear|tinted|0-100     Liquid Glass (Mac desktop) or the Dock''s glass (JanOS Desktop), clear to tinted'
    Write-Host '  janos icons small|smaller|default  size of the desktop icons'
    Write-Host '  janos appearance light|dark|auto [07:00 19:00]   light/dark mode, or both by time of day'
    Write-Host '  janos accent blue|purple|pink|red|orange|yellow|green|graphite|default   Mac accent color in Windows'
    Write-Host '  janos logo <picture>|default       change the boot logo'
    Write-Host '  janos sound <file.wav>|off|play    a startup sound at sign-in'
    Write-Host '  janos keys mac|off                 Mac shortcuts: Alt+C/V/X/Z/A/S/F/W/T/N/P/R/Q (PowerToys)'
    Write-Host '  janos protect [status]|on|off|scan|update|test   JanOS Protect, the malware shield'
    Write-Host '  janos protect check|allow <file>                 look at one file now | leave a file you trust alone'
    Write-Host '  janos protect quarantine [restore|delete <id>]   the files that were moved away | put one back | delete it'
    Write-Host '  janos protect monthly | schedule on|off          the monthly security update: now | by itself'
    Write-Host '  janos protect folders on|off|allow <app.exe>      private folders (apps you allow only)'
    Write-Host '  janos privacy                      which apps used the camera, microphone, location, screen'
    Write-Host '  janos watch add <url> ["text"]     a notice when a web page changes; also list, remove <n>'
    Write-Host '  janos battery never|always|battery|adapter|low   Low Power Mode: when it is on (low = at 20%)'
    Write-Host '  janos optimize on|off|status       snappier menus and sign-in, less in the background'
    Write-Host '  janos desktop janos|mac            the desktop: JanOS Desktop (JanOS''s own menu bar and Dock) or the Mac desktop'
    Write-Host '  janos restart                      close the desktop and open it again (a stuck menu, a slow desktop)'
    Write-Host '  janos screenshot windows|mac       screenshots with the Windows Snipping Tool (lighter) or the Mac tool'
    Write-Host '  janos desktop remove               take the Mac desktop off this PC, keep the rest of JanOS'
    Write-Host '  janos windows-update               check for Windows updates and install them'
    Write-Host '  janos update                       JanOS Update: JanOS and the Mac desktop, your versions, the newest, installing them'
    Write-Host '  janos update check                 only say whether a new JanOS release is out'
    Write-Host '  janos update notify on|off         a notice when a new JanOS release is out'
    Write-Host '  janos export [file.zip]            save your JanOS choices, boot picture and sound'
    Write-Host '  janos import <file.zip>            use saved choices on this PC'
    Write-Host '  janos uninstall                    undo JanOS'
}

$code = 0
# a mistake in what was typed (or a failure) is one clear line, not a PowerShell error page
trap { Write-Host "janos: $($_.Exception.Message)" -ForegroundColor Red; exit 1 }
switch ($Command.ToLower()) {
    'status' { Show-Status }
    'doctor' { $code = Invoke-Doctor }
    'report' { $code = New-JanOSReport { Show-Status } }
    'look' { $code = Set-Look $Value }
    'appearance' { $code = Set-AppearanceMode $Value $Value2 $Value3 }
    'logo' { $code = Set-JanOSBootLogo $Value }
    'sound' { $code = Set-StartupSound $Value }
    'keys' {
        switch ($Value.ToLower()) { 'mac' { $code = Set-MacKeys $true } 'off' { $code = Set-MacKeys $false } default { Write-Host 'Use: janos keys mac   or   janos keys off'; $code = 1 } }
    }
    'protect' { $code = Invoke-Protect $Value $Value2 $Value3 -Quiet:$Quiet -Progress:$Progress }
    'glass' { $code = Set-Glass $Value }
    'icons' { $code = Set-DesktopIconSize $Value }
    'battery' { $code = Set-LowPower $Value }
    'privacy' { $code = Show-PrivacyReport }
    'watch' { $code = Invoke-PageWatch $Value $Value2 $Value3 -Notify:$Notify }
    'optimize' { $code = Set-Optimize $Value }
    'restart' { $code = Restart-MacDesktop }
    'accent' { $code = Set-MacAccent $Value }
    'screenshot' { $code = Set-ScreenshotTool $Value }
    'desktop' {
        $code = Set-DesktopChoice $Value
    }
    'windows-update' { $code = Invoke-WindowsUpdate -Notify:$Notify }
    'update' {
        switch ($Value.ToLower()) {
            '' { $code = Update-JanOS }
            'check' { $code = Invoke-UpdateCheck -Notify:$Notify }
            'notify' {
                switch ($Value2.ToLower()) { 'on' { Set-UpdateNotice $true } 'off' { Set-UpdateNotice $false } default { Write-Host 'Use: janos update notify on   or   janos update notify off'; $code = 1 } }
            }
            default { Write-Host 'Use: janos update   or   janos update check   or   janos update notify on|off'; $code = 1 }
        }
    }
    'export' { $code = Export-JanOSSettings $Value }
    'import' { $code = Import-JanOSSettings $Value }
    'uninstall' { & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $SrcDir 'uninstall.ps1'); $code = $LASTEXITCODE }
    'version' { Write-Host "JanOS $JanOSVersion" }
    { $_ -in '', 'help', '-h', '--help', '/?' } { Show-Help }
    default { Write-Host "janos: no command `"$Command`". The commands: janos help" -ForegroundColor Red; $code = 1 }
}
exit [int]$code
