# JanOS installer (user part). Run it with install.cmd. It asks everything first, then works without stopping.
#   -BootLogo <file>    your own picture for the boot logo (PNG, JPG, BMP, GIF)
#   -DefaultLogo        use the JanOS logo even if another picture was used before
#   -Look Tahoe|Fast|Keep   desktop look (Tahoe: Liquid Glass, newest macOS look; Fast: plain, lightest)
#   -Yes                no questions, take the defaults
#   -DryRun             change nothing, only show what would be done
#   -SkipDesktop -SkipBootLogo -SkipSignIn -SkipIcons -SkipFastStartup -SkipRestorePoint -SkipProtect -SkipUpdateNotice
#                       leave that part out
#   -Include Desktop,Icons,Protect,...   put back parts left out last time (with -Yes, as JanOSSetup.exe uses it)
#   -Language en|fil|es|...   the language of the messages (src\messages.txt); remembered for later updates. English
#                       by default.
# Startup sound: assets\my-startup-sound.wav (your own, never uploaded) plays at sign-in when it is there.
# Boot picture, first found: -BootLogo, assets\my-boot-logo.* (your own, never uploaded), the picture used last time,
# assets\boot-logo.png (the JanOS logo that comes with JanOS).
param(
    [string]$BootLogo = '',
    [switch]$DefaultLogo,
    [ValidateSet('', 'Tahoe', 'Fast', 'Keep')][string]$Look = '',
    [switch]$Yes, [switch]$DryRun,
    [switch]$UpdateDesktop,
    [Alias('SkipWacOS')][switch]$SkipDesktop, [switch]$SkipOptimize, [switch]$SkipProtect, [switch]$SkipUpdateNotice, [switch]$SkipBootLogo, [switch]$SkipSignIn, [switch]$SkipIcons, [switch]$SkipFastStartup, [switch]$SkipRestorePoint,
    [string[]]$Include = @(),
    [string]$Language = ''
)
. (Join-Path $PSScriptRoot 'common.ps1')
. (Join-Path $PSScriptRoot 'images.ps1')
. (Join-Path $PSScriptRoot 'features.ps1')
. (Join-Path $PSScriptRoot 'protect.ps1')
$script:AssumeYes = [bool]$Yes
$script:DryRunMode = [bool]$DryRun
New-Item -ItemType Directory -Force $UserDir | Out-Null
$script:LogFile = Join-Path $UserDir 'install.log'
$work = Join-Path $env:TEMP ('janos-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work | Out-Null

$state = Read-State $UserStateFile
if ($Language) { Set-JanOSLanguage $Language } elseif ($state['Language']) { Set-JanOSLanguage ([string]$state['Language']) } else { Set-JanOSLanguage 'en' }

Write-Host ''
Write-Host ('  ' + (Get-Text 'header' $JanOSVersion)) -ForegroundColor White
Write-Host ''
$win = Get-WindowsInfo
Write-Log ("JanOS {0} install{1} on {2} (build {3}), firmware {4}" -f $JanOSVersion, $(if ($DryRun) { ' (dry run)' } else { '' }), $win.Name, $win.Build, $(if ($win.Uefi) { 'UEFI' } else { 'Legacy BIOS' }))
if ($win.Build -lt 10240) { Write-Log (Get-Text 'need_win') 'Red'; exit 1 }
if (-not $win.Is64) { Write-Log (Get-Text 'need_64') 'Red'; exit 1 }
if ($BootLogo -and -not (Test-Path -LiteralPath $BootLogo)) { Write-Log (Get-Text 'no_picture' $BootLogo) 'Red'; exit 1 }
if (Test-Admin) { Write-Log (Get-Text 'as_admin') 'Yellow' }

# ---------------------------------------------------------------- 1. choices (all questions first)
# Parts left out: from the -Skip... options, plus (with -Yes, as janos update uses it) what was left out last time.
$skip = @{ Desktop = [bool]$SkipDesktop; Optimize = [bool]$SkipOptimize; Protect = [bool]$SkipProtect; UpdateNotice = [bool]$SkipUpdateNotice; BootLogo = [bool]$SkipBootLogo; SignIn = [bool]$SkipSignIn; Icons = [bool]$SkipIcons; FastStartup = [bool]$SkipFastStartup; RestorePoint = [bool]$SkipRestorePoint }
if ($Yes -and $state['Skips']) { foreach ($n in @($state['Skips'])) { if ($skip.ContainsKey([string]$n)) { $skip[[string]$n] = $true } } }
$included = @($Include -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($n in $included) { foreach ($k in @($skip.Keys)) { if ($k -eq $n) { $skip[$k] = $false } } }
$plan = [ordered]@{ Optimize = $false; Desktop = $false; InstallDesktop = $false; JanOSDesktop = $false; Protect = $false; UpdateNotice = $false; Sound = $null; Look = 'Keep'; Icons = $false; BootLogo = $false; Spinner = $true; FastStartup = -not $skip.FastStartup; SignIn = $false }

$hasDesktop = Test-MacDesktop
if (-not $skip.Desktop) {
    # -UpdateDesktop (janos update, when a new official release of the desktop is out): its installer runs again
    if ($hasDesktop) { $plan.Desktop = $true; $plan.InstallDesktop = [bool]$UpdateDesktop; Write-Log (Get-Text 'desktop_have') 'Green' }
    elseif ((Get-DesktopChoice) -eq 'janos') { $plan.JanOSDesktop = $true }
    else {
        # the Mac desktop is made for Windows 11; on Windows 10 JanOS's own desktop comes first
        if (-not $win.DesktopSupported) { $plan.JanOSDesktop = Confirm-Choice (Get-Text 'q_janosdesk') $true }
        if (-not $plan.JanOSDesktop) {
            Write-Host (Get-Text 'desktop_what')
            Write-Host (Get-Text 'desktop_credit')
            if ($win.DesktopSupported) { $plan.InstallDesktop = Confirm-Choice (Get-Text 'q_desktop') $true }
            else {
                Write-Host (Get-Text 'desktop_old' $win.Name) -ForegroundColor Yellow
                $plan.InstallDesktop = Confirm-Choice (Get-Text 'q_desktop_try') $false
            }
        }
        if ($win.DesktopSupported -and -not $plan.InstallDesktop) { $plan.JanOSDesktop = Confirm-Choice (Get-Text 'q_janosdesk') $true }
        $plan.Desktop = $plan.InstallDesktop
        if (-not $plan.InstallDesktop -and -not $plan.JanOSDesktop) { $skip.Desktop = $true }
    }
}
if ($plan.Desktop) {
    $plan.Icons = -not $skip.Icons
    # the look
    if ($Look) { $plan.Look = $Look }
    else {
        $default = Get-DefaultLook
        $keepText = $default
        if ($hasDesktop -and (Test-LookSet)) { $keepText = Get-Text 'look_keep' (Get-JanOSLook) }
        if ($script:AssumeYes) { $a = '' }
        else {
            Write-Host ''
            Write-Host (Get-Text 'look_menu')
            $a = Read-Host (Get-Text 'look_ask' $keepText)
        }
        switch ($a.Trim()) { '1' { $plan.Look = 'Tahoe' } '2' { $plan.Look = 'Fast' } default { if ($hasDesktop) { $plan.Look = 'Keep' } else { $plan.Look = $default } } }
    }
    # nothing to keep: no look is set, so the desktop runs its own default; use the one that suits this PC
    if ($plan.Look -eq 'Keep' -and -not (Test-LookSet)) { $plan.Look = Get-DefaultLook }
    # the sign-in screen
    $authuxBuilds = 26100, 26120, 26200, 26300
    if (-not $skip.SignIn -and (Test-AuthUX)) { Write-Log (Get-Text 'signin_have') 'Green' }
    elseif (-not $skip.SignIn -and $authuxBuilds -contains $win.Build) {
        Write-Host ''
        Write-Host (Get-Text 'signin_what')
        $plan.SignIn = Confirm-Choice (Get-Text 'q_signin') $true
        if (-not $plan.SignIn) { $skip.SignIn = $true }
    } elseif (-not $skip.SignIn) { Write-Log (Get-Text 'signin_skip' $win.Build) 'DarkGray' }
}

# the boot picture
$logo = $null
if (-not $skip.BootLogo) {
    if (-not $win.Uefi) { Write-Log (Get-Text 'logo_legacy') 'Yellow' }
    elseif (Test-BitLockerOn) { Write-Log (Get-Text 'logo_bitlocker') 'Yellow' }
    else {
        $plan.BootLogo = $true
        $assets = Join-Path $PackageDir 'assets'
        $mine = Get-ChildItem -LiteralPath $assets -File -ErrorAction SilentlyContinue | Where-Object { $_.BaseName -eq 'my-boot-logo' } | Select-Object -First 1
        $installed = Get-ChildItem -LiteralPath (Join-Path $MachineDir 'HackBGRT') -Recurse -Filter splash.bmp -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($BootLogo) { $logo = @{ Path = $BootLogo; Kind = 'own'; Text = (Get-Text 'logo_yours' ([IO.Path]::GetFileName($BootLogo))) } }
        elseif ($DefaultLogo) { }
        elseif ($mine) { $logo = @{ Path = $mine.FullName; Kind = 'own'; Text = (Get-Text 'logo_yours' "assets\$($mine.Name)") } }
        elseif (Test-Path -LiteralPath $SavedLogo) { $logo = @{ Path = $SavedLogo; Kind = 'own'; Text = (Get-Text 'logo_last') } }
        elseif ($installed) { $logo = @{ Path = $installed.FullName; Kind = 'own'; Text = (Get-Text 'logo_installed') } }
        if (-not $logo) { $logo = @{ Path = (Join-Path $assets 'boot-logo.png'); Kind = 'builtin'; Text = (Get-Text 'logo_janos') } }
    }
}
$plan.RestorePoint = -not $skip.RestorePoint

# the extras: malware shield, update notice, startup sound
# speed settings (janos optimize): on every PC, unless you left them out or turned them off
$plan.Optimize = -not $skip.Optimize -and -not $state['OptimizeOff']
if (-not $skip.Protect) {
    if ($state['Protect']) { $plan.Protect = $true }
    else {
        Write-Host ''
        Write-Host (Get-Text 'protect_what')
        $plan.Protect = Confirm-Choice (Get-Text 'q_protect') $true
        if (-not $plan.Protect) { $skip.Protect = $true }
    }
}
if (-not $skip.UpdateNotice) {
    if ($state['UpdateNotice']) { $plan.UpdateNotice = $true }
    else {
        $plan.UpdateNotice = Confirm-Choice (Get-Text 'q_update') $true
        if (-not $plan.UpdateNotice) { $skip.UpdateNotice = $true }
    }
}
$mySound = Get-ChildItem -LiteralPath (Join-Path $PackageDir 'assets') -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq 'my-startup-sound.wav' } | Select-Object -First 1
if ($mySound) { $plan.Sound = $mySound.FullName }

Write-Host ''
Write-Host (Get-Text 'will') -ForegroundColor White
if ($plan.RestorePoint) { Write-Host ('  - ' + (Get-Text 'will_restore')) }
if ($plan.InstallDesktop) { Write-Host ('  - ' + (Get-Text 'will_desktop')) }
if ($plan.JanOSDesktop) { Write-Host ('  - ' + (Get-Text 'will_janosdesk')) }
if ($plan.Desktop) { Write-Host ('  - ' + (Get-Text 'will_taskbar')) }
if ($plan.Look -ne 'Keep') { Write-Host ('  - ' + (Get-Text 'will_look' $plan.Look)) }
if ($plan.Icons) { Write-Host ('  - ' + (Get-Text 'will_icons')) }
if ($plan.BootLogo) {
    Write-Host ('  - ' + (Get-Text 'will_logo' $logo.Text))
    Write-Host ('  - ' + (Get-Text 'will_guard'))
}
Write-Host ('  - ' + (Get-Text 'will_dots'))
if ($plan.FastStartup) { Write-Host ('  - ' + (Get-Text 'will_fast')) }
if ($plan.SignIn) { Write-Host ('  - ' + (Get-Text 'will_signin')) }
if ($plan.Optimize) { Write-Host ('  - ' + (Get-Text 'will_optimize')) }
if ($plan.Protect) { Write-Host ('  - ' + (Get-Text 'will_protect')) }
if ($plan.UpdateNotice) { Write-Host ('  - ' + (Get-Text 'will_update')) }
if ($plan.Sound) { Write-Host ('  - ' + (Get-Text 'will_sound')) }
Write-Host ('  - ' + (Get-Text 'will_janos'))
Write-Host (Get-Text 'admin_once')
if (-not (Confirm-Choice (Get-Text 'q_start') $true)) { Write-Log (Get-Text 'cancelled'); exit 0 }
# the steps below, for JanOSSetup.exe's progress bar (2 = the administrator part and the janos command)
$janosDesk = $plan.JanOSDesktop -or (Get-DesktopChoice) -eq 'janos'
Add-SetupStep (2 + [int]$janosDesk + [int][bool]$plan.InstallDesktop + [int][bool]$plan.Desktop + [int][bool]$plan.Icons + [int][bool]$plan.BootLogo +
    [int][bool]$plan.Optimize + [int][bool]$plan.Protect + [int][bool]$plan.UpdateNotice + [int][bool]$plan.Sound)

# ---------------------------------------------------------------- 2. the Mac desktop
if ($plan.InstallDesktop) {
    Invoke-Step (Get-Text 'step_desktop') {
        if ($script:DryRunMode) { Write-Log '  [dry run] would download the latest official Mac desktop release, check its SHA-256 and run its installer' 'DarkGray'; return }
        $found = Get-MacDesktopRelease
        $rel = $null; $src = $null
        if ($found) { $rel = $found.Release; $src = $found.Source }
        if (-not $rel) { throw "could not reach the Mac desktop releases. Install it by hand from $DesktopReleasePage and run install.cmd again." }
        $asset = @($rel.assets) | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
        if (-not $asset) { throw 'the latest Mac desktop release has no .zip package' }
        $url = [string]$asset.browser_download_url
        if (-not $url.StartsWith($src.Origin, [StringComparison]::OrdinalIgnoreCase)) { throw "the package is not on the Mac desktop's project ($url)" }
        if (-not ([string]$asset.digest -match '^sha256:([0-9a-fA-F]{64})$')) { throw 'the package has no SHA-256 to check' }
        $sha = $Matches[1].ToUpper()
        $zip = Join-Path $work ([IO.Path]::GetFileName([string]$asset.name))
        Write-Log ('  ' + (Get-Text 'desktop_download' @($rel.tag_name, $src.Name)))
        Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $url -OutFile $zip
        if ((Get-FileSha256 $zip) -ne $sha) { throw 'the download does not match the published SHA-256; nothing was installed' }
        Write-Log ('  ' + (Get-Text 'sha_ok')) 'Green'
        $pkg = Join-Path $work 'desktop'
        Expand-Archive -LiteralPath $zip -DestinationPath $pkg -Force
        $setup = Get-ChildItem -LiteralPath $pkg -Recurse -Filter instalar.ps1 | Select-Object -First 1
        if (-not $setup) { throw 'the Mac desktop package has no instalar.ps1' }
        # Its installer runs in its own silent mode (-Silencioso, made by its author for unattended runs): no questions,
        # yes to everything JanOS used to tell people to answer (all of it, fonts, sounds, cursor, start at sign-in).
        # What it prints goes to the log, so this window shows JanOS's messages in the chosen language.
        Write-Log ('  ' + (Get-Text 'desktop_installing'))
        # what this PC had set in the desktop (widgets, Dock...): put back after its installer, which may reset it
        $script:DesktopSettingsKept = Read-DesktopSettings
        $out = Join-Path $work 'desktop-out.txt'; $err = Join-Path $work 'desktop-err.txt'
        $p = Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $setup.FullName), '-Silencioso') -WorkingDirectory $setup.DirectoryName -Wait -PassThru -NoNewWindow -RedirectStandardOutput $out -RedirectStandardError $err
        $said = @(foreach ($f in $out, $err) { if (Test-Path -LiteralPath $f) { [IO.File]::ReadAllLines($f, [Console]::OutputEncoding) } }) | Where-Object { $_.Trim() }
        if ($script:LogFile -and $said) { Add-Content -LiteralPath $script:LogFile -Value ($said | ForEach-Object { "    desktop installer: $_" }) -Encoding UTF8 }
        if (-not (Test-MacDesktop)) { throw "the Mac desktop installer ended (code $($p.ExitCode)) but the Mac desktop is not there: $(($said | Select-Object -Last 2) -join ' ')" }
        $state['DesktopInstalledByJanOS'] = $true
        Save-State $state $UserStateFile
        Write-Log ('  ' + (Get-Text 'desktop_done')) 'Green'
    }
    if (-not (Test-MacDesktop) -and -not $script:DryRunMode) { $plan.Desktop = $false; $plan.Icons = $false; $plan.SignIn = $false }
}

# ---------------------------------------------------------------- 3. desktop settings, look, Windows taskbar at sign-in
if ($plan.Desktop) {
    Invoke-Step (Get-Text 'step_taskbar') {
        $want = @{ barra_bateria_estilo = 'separado'; ocultar_windows = '1' }
        foreach ($k in $DesktopUpdateOff.Keys) { $want[$k] = $DesktopUpdateOff[$k] }
        if ($plan.Look -ne 'Keep') { foreach ($k in $Looks[$plan.Look].Keys) { $want[$k] = $Looks[$plan.Look][$k] } }
        $janosKeys = @($want.Keys)
        if ($script:DesktopSettingsKept) {
            $now = Read-DesktopSettings
            foreach ($k in $script:DesktopSettingsKept.Keys) {
                if (-not $want.ContainsKey($k) -and $now[$k] -ne $script:DesktopSettingsKept[$k]) { $want[$k] = $script:DesktopSettingsKept[$k] }
            }
            if ($want.Count -gt $janosKeys.Count) { Write-Log "  $($want.Count - $janosKeys.Count) of this PC's desktop settings put back after the desktop's installer" }
        }
        # While the desktop runs it turns auto-hide off and keeps the real choice in barra_windows_ocultar_antes.
        $autoHide = Get-TaskbarAutoHide
        $desktopChoice = Get-DesktopSetting 'barra_windows_ocultar_antes'
        if ((Test-MacDesktopRunning) -and $null -ne $desktopChoice) { $autoHide = ($desktopChoice -eq '1') }
        $hideIcons = (Get-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue).HideIcons
        Invoke-Change (Get-Text 'do_taskbar') {
            Save-DesktopBefore $state $janosKeys
            Save-Before $state 'TaskbarAutoHideBefore' $autoHide
            Save-Before $state 'HideIconsBefore' $hideIcons
            Save-State $state $UserStateFile
            Stop-MacDesktop
            Set-DesktopSettings $want
            # The desktop shows the Windows taskbar again when it closes; with auto-hide on, nothing of Windows shows at
            # sign-in. It notes this (barra_windows_ocultar_antes=1) and puts auto-hide back each time it closes.
            Set-TaskbarAutoHide $true
            if ((Get-DesktopChoice) -ne 'janos') { Set-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -Value 1 -Type DWord }
            if ((Get-DesktopChoice) -eq 'janos') { Write-Log '  the Mac desktop stays closed: JanOS Desktop is the desktop (janos desktop mac switches back)' }
            else {
                Start-MacDesktop
                if (Wait-DesktopSetting 'barra_windows_ocultar_antes' '1') { Write-Log ('  ' + (Get-Text 'taskbar_ok')) 'Green' }
                else { Write-Log ('  ' + (Get-Text 'taskbar_later')) 'Yellow' }
            }
        }
    }
}

# ---------------------------------------------------------------- 4. Mac icons (the .ico files the desktop's icon tool needs)
if ($plan.Icons) {
    Invoke-Step (Get-Text 'step_icons') {
        $target = Join-Path $DesktopDir 'bin\icones-sistema'
        if ($script:DryRunMode -and -not (Test-MacDesktop)) { Write-Log '  [dry run] would make the Mac icons from the pictures the Mac desktop installs, then point Windows to them' 'DarkGray'; return }
        if ($script:DryRunMode) { $target = Join-Path $work 'icons-test' }
        $r = New-SystemIconSet -IconRoot (Join-Path $DesktopDir 'icones') -OutDir $target
        Write-Log ('  ' + (Get-Text 'icons_made' $r.Made) + $(if ($script:DryRunMode) { " (test copy in $target)" } else { '' }))
        if ($r.Missing.Count) { throw ("no picture for: " + ($r.Missing -join ', ') + '. Icons left as they are.') }
        Invoke-Change (Get-Text 'do_icons') {
            $orphans = Clear-OrphanMacIcon
            if ($orphans) { Write-Log "  cleared $orphans Mac icon settings an earlier run left with no backup" }
            Invoke-DesktopIconTool 'icones-sistema.ps1'
            $state['Icons'] = $true
            Save-State $state $UserStateFile
        }
    }
}

# ---------------------------------------------------------------- 5. boot logo picture
$script:BootBmp = ''
if ($plan.BootLogo) {
    Invoke-Step (Get-Text 'step_logo') {
        $screen = Get-ScreenSize
        $bmp = Join-Path $work 'splash.bmp'
        New-BootBmp -Source $logo.Path -Kind $logo.Kind -Path $bmp -ScreenWidth $screen.Width -ScreenHeight $screen.Height
        Write-Log ('  ' + (Get-Text 'logo_ready' $logo.Text))
        if (-not $script:DryRunMode -and $logo.Path -ne $SavedLogo) { Copy-Item -LiteralPath $bmp -Destination $SavedLogo -Force }
        $script:BootBmp = $bmp
    }
    if (-not $script:BootBmp) { $plan.BootLogo = $false }
}

# ---------------------------------------------------------------- 6. administrator part (one Windows prompt)
$steps = @()
if ($plan.RestorePoint) { $steps += 'RestorePoint' }
if ($plan.BootLogo) { $steps += 'BootLogo' }
if ($plan.Spinner) { $steps += 'Spinner' }
if ($plan.FastStartup) { $steps += 'FastStartup' }
if ($plan.Icons -and ($state['Icons'] -or $script:DryRunMode)) { $steps += 'IconsExtra' }
if ($plan.SignIn) { $steps += 'SignIn' }
if ($plan.BootLogo -or $plan.Spinner) { $steps += 'Guard' }
Invoke-Step (Get-Text 'step_admin') {
    $code = Invoke-AdminPart 'install-admin.ps1' $steps -Bmp $script:BootBmp
    if ($code) { throw "the administrator part ended with code $code (details in $($script:LogFile))" }
}

# ---------------------------------------------------------------- 7. the janos command and Start menu shortcuts
Invoke-Step (Get-Text 'step_janos') {
    Invoke-Change (Get-Text 'do_copy' $AppDir) {
        if ($PackageDir.TrimEnd('\') -ne $AppDir.TrimEnd('\')) {
            New-Item -ItemType Directory -Force (Join-Path $AppDir 'src'), (Join-Path $AppDir 'assets') | Out-Null
            New-Item -ItemType Directory -Force (Join-Path $AppDir 'rules') | Out-Null
            foreach ($f in 'install.cmd', 'uninstall.cmd', 'janos.cmd', 'LICENSE', 'README.md', 'THIRD-PARTY-NOTICES.md', 'rules\protect-rules.json', 'rules\protect-key.txt') {
                $from = Join-Path $PackageDir $f
                if (Test-Path -LiteralPath $from) { Copy-Item -LiteralPath $from -Destination (Join-Path $AppDir $f) -Force }
            }
            # files are overwritten, not the folder removed: janos update runs from this folder
            $newSrc = @(Get-ChildItem -LiteralPath $SrcDir -File)
            foreach ($f in $newSrc) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $AppDir "src\$($f.Name)") -Force }
            Get-ChildItem -LiteralPath (Join-Path $AppDir 'src') -File | Where-Object { $newSrc.Name -notcontains $_.Name } | Remove-Item -Force
            $logoFile = Join-Path $PackageDir 'assets\boot-logo.png'
            if (Test-Path -LiteralPath $logoFile) { Copy-Item -LiteralPath $logoFile -Destination (Join-Path $AppDir 'assets\boot-logo.png') -Force }
        }
        if (Add-JanOSToPath) { $state['PathAdded'] = $true }
        New-JanOSShortcuts
        $state['Shortcuts'] = $true
        $state['Version'] = $JanOSVersion
        $state['Language'] = $script:JanOSLanguage
        $state['Skips'] = @($skip.Keys | Where-Object { $skip[$_] } | Sort-Object)
        Save-State $state $UserStateFile
    }
}

# ---------------------------------------------------------------- JanOS Desktop, when it is the desktop: built again from
# this JanOS (only if its source changed), and started again
if ($janosDesk) {
    Invoke-Step 'JanOS Desktop' {
        if ((Get-DesktopChoice) -ne 'janos') { if (Set-DesktopChoice 'janos') { throw 'JanOS Desktop did not start (janos doctor)' }; $state = Read-State $UserStateFile; return }
        if (-not (Install-JanOSDesktop)) { throw 'JanOS Desktop could not be built' }
        if (-not $script:DryRunMode) {
            Stop-MacDesktop
            Disable-MacDesktopTask
            Start-JanOSDesktop
            if (-not (Test-JanOSDesktopRunning)) { throw 'JanOS Desktop did not start (janos doctor)' }
        }
    }
}

# ---------------------------------------------------------------- 8. extras (tasks for this account, run from the copy in $AppDir)
if ($plan.Optimize) { Invoke-Step (Get-Text 'step_optimize') { Invoke-Change (Get-Text 'will_optimize') { Enable-Optimize } } }
if ($plan.Protect) { Invoke-Step (Get-Text 'step_protect') { [void](Set-Protect $true) } }
if ($plan.UpdateNotice) { Invoke-Step (Get-Text 'step_update') { Set-UpdateNotice $true } }
if ($plan.Sound) { Invoke-Step (Get-Text 'step_sound') { if (Set-StartupSound $plan.Sound) { throw 'not set' } } }
if (-not $script:DryRunMode) { [void](Update-JanOSTaskActions) }   # tasks of older versions: no terminal window at sign-in
if (-not $script:DryRunMode) { $state = Read-State $UserStateFile; $state['Skips'] = @($skip.Keys | Where-Object { $skip[$_] } | Sort-Object); Save-State $state $UserStateFile }

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ''
if ($script:DryRunMode) { Write-Log (Get-Text 'done_dry') 'Green' }
elseif ($script:Failures) { Write-Log (Get-Text 'done_partial') 'Yellow' }
else { Write-Log (Get-Text 'done_ok') 'Green' }
Write-Log (Get-Text 'log' $script:LogFile) 'DarkGray'
exit [int]($script:Failures -gt 0)
