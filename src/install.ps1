# JanOS installer (user part). Run it with install.cmd. It asks everything first, then works without stopping.
#   -BootLogo <file>    your own picture for the boot logo (PNG, JPG, BMP, GIF)
#   -DefaultLogo        use the JanOS logo even if another picture was used before
#   -Look Tahoe|Fast|Keep   desktop look (Tahoe: Liquid Glass, newest macOS look; Fast: plain, lightest)
#   -Yes                no questions, take the defaults
#   -DryRun             change nothing, only show what would be done
#   -SkipDesktop -SkipBootLogo -SkipSignIn -SkipIcons -SkipFastStartup -SkipRestorePoint -SkipProtect -SkipUpdateNotice
#                       leave that part out
#   -Include Desktop,Icons,Protect,...   put back parts left out last time (with -Yes, as JanOSSetup.exe uses it)
# Startup sound: assets\my-startup-sound.wav (your own, never uploaded) plays at sign-in when it is there.
# Boot picture, first found: -BootLogo, assets\my-boot-logo.* (your own, never uploaded), the picture used last time,
# assets\boot-logo.png (the JanOS logo that comes with JanOS).
param(
    [string]$BootLogo = '',
    [switch]$DefaultLogo,
    [ValidateSet('', 'Tahoe', 'Fast', 'Keep')][string]$Look = '',
    [switch]$Yes, [switch]$DryRun,
    [Alias('SkipWacOS')][switch]$SkipDesktop, [switch]$SkipProtect, [switch]$SkipUpdateNotice, [switch]$SkipBootLogo, [switch]$SkipSignIn, [switch]$SkipIcons, [switch]$SkipFastStartup, [switch]$SkipRestorePoint,
    [string[]]$Include = @()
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

Write-Host ''
Write-Host "  JanOS $JanOSVersion - Mac-style startup and desktop for Windows 10 and 11" -ForegroundColor White
Write-Host ''
$win = Get-WindowsInfo
Write-Log ("JanOS {0} install{1} on {2} (build {3}), firmware {4}" -f $JanOSVersion, $(if ($DryRun) { ' (dry run)' } else { '' }), $win.Name, $win.Build, $(if ($win.Uefi) { 'UEFI' } else { 'Legacy BIOS' }))
if ($win.Build -lt 10240) { Write-Log 'JanOS needs Windows 10 or 11.' 'Red'; exit 1 }
if (-not $win.Is64) { Write-Log 'JanOS needs 64-bit Windows.' 'Red'; exit 1 }
if ($BootLogo -and -not (Test-Path -LiteralPath $BootLogo)) { Write-Log "Picture not found: $BootLogo" 'Red'; exit 1 }
if (Test-Admin) { Write-Log 'Note: install.cmd was started as administrator. It works, but the Mac desktop is installed for the account that runs it.' 'Yellow' }

# ---------------------------------------------------------------- 1. choices (all questions first)
$state = Read-State $UserStateFile
# Parts left out: from the -Skip... options, plus (with -Yes, as janos update uses it) what was left out last time.
$skip = @{ Desktop = [bool]$SkipDesktop; Protect = [bool]$SkipProtect; UpdateNotice = [bool]$SkipUpdateNotice; BootLogo = [bool]$SkipBootLogo; SignIn = [bool]$SkipSignIn; Icons = [bool]$SkipIcons; FastStartup = [bool]$SkipFastStartup; RestorePoint = [bool]$SkipRestorePoint }
if ($Yes -and $state['Skips']) { foreach ($n in @($state['Skips'])) { if ($skip.ContainsKey([string]$n)) { $skip[[string]$n] = $true } } }
$included = @($Include -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($n in $included) { foreach ($k in @($skip.Keys)) { if ($k -eq $n) { $skip[$k] = $false } } }
$plan = [ordered]@{ Desktop = $false; InstallDesktop = $false; Protect = $false; UpdateNotice = $false; Sound = $null; Look = 'Keep'; Icons = $false; BootLogo = $false; Spinner = $true; FastStartup = -not $skip.FastStartup; SignIn = $false }

$hasDesktop = Test-MacDesktop
if (-not $skip.Desktop) {
    if ($hasDesktop) { $plan.Desktop = $true; Write-Log 'The Mac desktop is already installed.' 'Green' }
    else {
        Write-Host 'The Mac desktop: menu bar, Dock, Finder, Spotlight, Launchpad and Mac apps.'
        Write-Host "$DesktopCredit JanOS downloads it from its official release."
        if ($win.DesktopSupported) { $plan.InstallDesktop = Confirm-Choice 'Download and install the Mac desktop?' $true }
        else {
            Write-Host "The Mac desktop is made for Windows 11 22H2 or newer; on $($win.Name) parts of it may not work." -ForegroundColor Yellow
            # -Include Desktop (JanOSSetup.exe with the Mac desktop ticked) answers yes
            $plan.InstallDesktop = Confirm-Choice 'Try the Mac desktop anyway?' ($included -contains 'Desktop')
        }
        $plan.Desktop = $plan.InstallDesktop
        if (-not $plan.InstallDesktop) { $skip.Desktop = $true }
    }
}
if ($plan.Desktop) {
    $plan.Icons = -not $skip.Icons
    # the look
    if ($Look) { $plan.Look = $Look }
    else {
        $default = Get-DefaultLook
        $keepText = $default
        if ($hasDesktop) { $keepText = 'keep ' + (Get-JanOSLook) }
        if ($script:AssumeYes) { $a = '' }
        else {
            Write-Host ''
            Write-Host 'Look:  1) Tahoe - Liquid Glass and real glass, the newest macOS look'
            Write-Host '       2) Fast  - plain glass, lightest on the PC'
            Write-Host "       (the glass stays frosted by itself on low-power PCs. Change it later: janos look tahoe|fast|auto)"
            $a = Read-Host "1, 2 or Enter = $keepText"
        }
        switch ($a.Trim()) { '1' { $plan.Look = 'Tahoe' } '2' { $plan.Look = 'Fast' } default { if ($hasDesktop) { $plan.Look = 'Keep' } else { $plan.Look = $default } } }
    }
    # the sign-in screen
    $authuxBuilds = 26100, 26120, 26200, 26300
    if (-not $skip.SignIn -and (Test-AuthUX)) { Write-Log 'Mac-style sign-in screen is already in use.' 'Green' }
    elseif (-not $skip.SignIn -and $authuxBuilds -contains $win.Build) {
        Write-Host ''
        Write-Host 'Mac-style sign-in and lock screen (AuthUX, comes with the Mac desktop).'
        Write-Host 'If the sign-in screen ever fails: press Ctrl+Alt+Shift+W twice to get the Windows one back.'
        $plan.SignIn = Confirm-Choice 'Use the Mac-style sign-in screen?' $true
        if (-not $plan.SignIn) { $skip.SignIn = $true }
    } elseif (-not $skip.SignIn) { Write-Log "Mac-style sign-in screen: skipped (needs Windows 11 24H2 or newer, this is build $($win.Build))." 'DarkGray' }
}

# the boot picture
$logo = $null
if (-not $skip.BootLogo) {
    if (-not $win.Uefi) { Write-Log 'Boot logo: skipped (this PC starts in Legacy BIOS mode; the logo needs UEFI).' 'Yellow' }
    elseif (Test-BitLockerOn) { Write-Log 'Boot logo: skipped (BitLocker is on; changing the boot loader would ask for the recovery key).' 'Yellow' }
    else {
        $plan.BootLogo = $true
        $assets = Join-Path $PackageDir 'assets'
        $mine = Get-ChildItem -LiteralPath $assets -File -ErrorAction SilentlyContinue | Where-Object { $_.BaseName -eq 'my-boot-logo' } | Select-Object -First 1
        $installed = Get-ChildItem -LiteralPath (Join-Path $MachineDir 'HackBGRT') -Recurse -Filter splash.bmp -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($BootLogo) { $logo = @{ Path = $BootLogo; Kind = 'own'; Text = "your picture ($([IO.Path]::GetFileName($BootLogo)))" } }
        elseif ($DefaultLogo) { }
        elseif ($mine) { $logo = @{ Path = $mine.FullName; Kind = 'own'; Text = "your picture (assets\$($mine.Name))" } }
        elseif (Test-Path -LiteralPath $SavedLogo) { $logo = @{ Path = $SavedLogo; Kind = 'own'; Text = 'the boot picture you used last time' } }
        elseif ($installed) { $logo = @{ Path = $installed.FullName; Kind = 'own'; Text = 'the boot picture already installed' } }
        if (-not $logo) { $logo = @{ Path = (Join-Path $assets 'boot-logo.png'); Kind = 'builtin'; Text = 'the JanOS logo' } }
    }
}
$plan.RestorePoint = -not $skip.RestorePoint

# the extras: malware shield, update notice, startup sound
if (-not $skip.Protect) {
    if ($state['Protect']) { $plan.Protect = $true }
    else {
        Write-Host ''
        Write-Host 'JanOS Protect: moves known malware in Downloads, Desktop and Startup to the Recycle Bin, warns about'
        Write-Host 'programs disguised as documents, and scans when the PC is idle (with Microsoft Defender).'
        $plan.Protect = Confirm-Choice 'Turn on JanOS Protect?' $true
        if (-not $plan.Protect) { $skip.Protect = $true }
    }
}
if (-not $skip.UpdateNotice) {
    if ($state['UpdateNotice']) { $plan.UpdateNotice = $true }
    else {
        $plan.UpdateNotice = Confirm-Choice 'Show a notice when a new JanOS release is out?' $true
        if (-not $plan.UpdateNotice) { $skip.UpdateNotice = $true }
    }
}
$mySound = Get-ChildItem -LiteralPath (Join-Path $PackageDir 'assets') -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq 'my-startup-sound.wav' } | Select-Object -First 1
if ($mySound) { $plan.Sound = $mySound.FullName }

Write-Host ''
Write-Host 'JanOS will:' -ForegroundColor White
if ($plan.RestorePoint) { Write-Host '  - make a Windows restore point first' }
if ($plan.InstallDesktop) { Write-Host '  - download and install the Mac desktop (official release, SHA-256 checked)' }
if ($plan.Desktop) { Write-Host '  - show the battery percentage in the menu bar, hide the Windows taskbar and desktop icons at sign-in' }
if ($plan.Look -ne 'Keep') { Write-Host "  - use the $($plan.Look) look" }
if ($plan.Icons) { Write-Host '  - use Mac icons for folders, drives, Trash and file types' }
if ($plan.BootLogo) {
    Write-Host "  - show $($logo.Text) at power-on instead of the Windows logo (HackBGRT, SHA-256 checked)"
    Write-Host '  - keep the boot logo in place after Windows updates (boot guard)'
}
Write-Host '  - hide the spinning dots under the boot logo'
if ($plan.FastStartup) { Write-Host '  - turn on Fast Startup' }
if ($plan.SignIn) { Write-Host '  - use the Mac-style sign-in and lock screen' }
if ($plan.Protect) { Write-Host '  - turn on JanOS Protect' }
if ($plan.UpdateNotice) { Write-Host '  - show a notice when a new JanOS release is out' }
if ($plan.Sound) { Write-Host '  - play assets\my-startup-sound.wav when you sign in' }
Write-Host '  - add the janos command (janos help lists it all) and Start menu shortcuts'
Write-Host 'Windows asks once for administrator rights (restore point, boot logo, startup, system icons).'
if (-not (Confirm-Choice 'Start?' $true)) { Write-Log 'Cancelled, nothing changed.'; exit 0 }

# ---------------------------------------------------------------- 2. the Mac desktop
if ($plan.InstallDesktop) {
    Invoke-Step 'Mac desktop' {
        if ($script:DryRunMode) { Write-Log '  [dry run] would download the latest official Mac desktop release, check its SHA-256 and run its installer' 'DarkGray'; return }
        $rel = $null; $src = $null
        foreach ($s in $DesktopSources) {
            try { $rel = Invoke-RestMethod -UseBasicParsing -Headers $UserAgentHeader -Uri $s.Manifest -TimeoutSec 20; $src = $s; if ($rel.assets) { break } } catch { Write-Log "  $($s.Name) not reachable: $($_.Exception.Message)" 'DarkGray' }
        }
        if (-not $rel) { throw "could not reach the Mac desktop releases. Install it by hand from $DesktopReleasePage and run install.cmd again." }
        $asset = @($rel.assets) | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
        if (-not $asset) { throw 'the latest Mac desktop release has no .zip package' }
        $url = [string]$asset.browser_download_url
        if (-not $url.StartsWith($src.Origin, [StringComparison]::OrdinalIgnoreCase)) { throw "the package is not on the Mac desktop's project ($url)" }
        if (-not ([string]$asset.digest -match '^sha256:([0-9a-fA-F]{64})$')) { throw 'the package has no SHA-256 to check' }
        $sha = $Matches[1].ToUpper()
        $zip = Join-Path $work ([IO.Path]::GetFileName([string]$asset.name))
        Write-Log "  downloading the Mac desktop $($rel.tag_name) from $($src.Name)..."
        Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $url -OutFile $zip
        if ((Get-FileSha256 $zip) -ne $sha) { throw 'the download does not match the published SHA-256; nothing was installed' }
        Write-Log '  SHA-256 checked.' 'Green'
        $pkg = Join-Path $work 'desktop'
        Expand-Archive -LiteralPath $zip -DestinationPath $pkg -Force
        $setup = Get-ChildItem -LiteralPath $pkg -Recurse -Filter instalar.ps1 | Select-Object -First 1
        if (-not $setup) { throw 'the Mac desktop package has no instalar.ps1' }
        Write-Host ''
        Write-Host '  The Mac desktop installer asks its own questions in Portuguese:' -ForegroundColor Yellow
        Write-Host '    s = yes, n = no. "O que instalar?" -> 1 (everything). "Baixar ..." = download fonts/sounds/cursor.'
        Write-Host '    "Abrir ... sozinho toda vez que voce entrar no Windows?" -> s (start the Mac desktop at every sign-in).'
        Write-Host ''
        $p = Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $setup.FullName)) -WorkingDirectory $setup.DirectoryName -Wait -PassThru -NoNewWindow
        if (-not (Test-MacDesktop)) { throw "the Mac desktop installer ended (code $($p.ExitCode)) but the Mac desktop is not there" }
        $state['DesktopInstalledByJanOS'] = $true
        Save-State $state $UserStateFile
        Write-Log '  Mac desktop installed.' 'Green'
    }
    if (-not (Test-MacDesktop) -and -not $script:DryRunMode) { $plan.Desktop = $false; $plan.Icons = $false; $plan.SignIn = $false }
}

# ---------------------------------------------------------------- 3. desktop settings, look, Windows taskbar at sign-in
if ($plan.Desktop) {
    Invoke-Step 'Menu bar, look and Windows taskbar' {
        $want = @{ barra_bateria_estilo = 'separado'; ocultar_windows = '1' }
        if ($plan.Look -ne 'Keep') { foreach ($k in $Looks[$plan.Look].Keys) { $want[$k] = $Looks[$plan.Look][$k] } }
        # While the desktop runs it turns auto-hide off and keeps the real choice in barra_windows_ocultar_antes.
        $autoHide = Get-TaskbarAutoHide
        $desktopChoice = Get-DesktopSetting 'barra_windows_ocultar_antes'
        if ((Test-MacDesktopRunning) -and $null -ne $desktopChoice) { $autoHide = ($desktopChoice -eq '1') }
        $hideIcons = (Get-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue).HideIcons
        $what = 'close the Mac desktop, set battery % beside the battery icon, hide Windows while it runs'
        if ($plan.Look -ne 'Keep') { $what += ", use the $($plan.Look) look" }
        Invoke-Change ($what + ', auto-hide the Windows taskbar, hide Windows desktop icons, start the Mac desktop') {
            Save-DesktopBefore $state @($want.Keys)
            Save-Before $state 'TaskbarAutoHideBefore' $autoHide
            Save-Before $state 'HideIconsBefore' $hideIcons
            Save-State $state $UserStateFile
            Stop-MacDesktop
            Set-DesktopSettings $want
            # The desktop shows the Windows taskbar again when it closes; with auto-hide on, nothing of Windows shows at
            # sign-in. It notes this (barra_windows_ocultar_antes=1) and puts auto-hide back each time it closes.
            Set-TaskbarAutoHide $true
            Set-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -Value 1 -Type DWord
            Start-MacDesktop
            if (Wait-DesktopSetting 'barra_windows_ocultar_antes' '1') { Write-Log '  The Mac desktop took over the taskbar setting.' 'Green' }
            else { Write-Log '  The Mac desktop did not confirm the taskbar setting yet (it will at the next sign-in).' 'Yellow' }
        }
    }
}

# ---------------------------------------------------------------- 4. Mac icons (the .ico files the desktop's icon tool needs)
if ($plan.Icons) {
    Invoke-Step 'Mac icons' {
        $target = Join-Path $DesktopDir 'bin\icones-sistema'
        if ($script:DryRunMode -and -not (Test-MacDesktop)) { Write-Log '  [dry run] would make the Mac icons from the pictures the Mac desktop installs, then point Windows to them' 'DarkGray'; return }
        if ($script:DryRunMode) { $target = Join-Path $work 'icons-test' }
        $r = New-SystemIconSet -IconRoot (Join-Path $DesktopDir 'icones') -OutDir $target
        Write-Log ("  {0} icons made{1}" -f $r.Made, $(if ($script:DryRunMode) { " (test copy in $target)" } else { '' }))
        if ($r.Missing.Count) { throw ("no picture for: " + ($r.Missing -join ', ') + '. Icons left as they are.') }
        Invoke-Change 'point Windows to the Mac icons (the desktop''s tools\icones-sistema.ps1)' {
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $DesktopDir 'tools\icones-sistema.ps1') | Out-Null
            if ($LASTEXITCODE) { throw "icones-sistema.ps1 ended with code $LASTEXITCODE" }
            $state['Icons'] = $true
            Save-State $state $UserStateFile
        }
    }
}

# ---------------------------------------------------------------- 5. boot logo picture
$script:BootBmp = ''
if ($plan.BootLogo) {
    Invoke-Step 'Boot logo picture' {
        $screen = Get-ScreenSize
        $bmp = Join-Path $work 'splash.bmp'
        New-BootBmp -Source $logo.Path -Kind $logo.Kind -Path $bmp -ScreenWidth $screen.Width -ScreenHeight $screen.Height
        Write-Log ("  ready: {0} ({1})" -f $logo.Text, $bmp)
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
Invoke-Step 'Administrator part' {
    $code = Invoke-AdminPart 'install-admin.ps1' $steps -Bmp $script:BootBmp
    if ($code) { throw "the administrator part ended with code $code (details in $($script:LogFile))" }
}

# ---------------------------------------------------------------- 7. the janos command and Start menu shortcuts
Invoke-Step 'janos command' {
    Invoke-Change "copy JanOS to $AppDir, add the janos command and Start menu shortcuts" {
        if ($PackageDir.TrimEnd('\') -ne $AppDir.TrimEnd('\')) {
            New-Item -ItemType Directory -Force (Join-Path $AppDir 'src'), (Join-Path $AppDir 'assets') | Out-Null
            New-Item -ItemType Directory -Force (Join-Path $AppDir 'rules') | Out-Null
            foreach ($f in 'install.cmd', 'uninstall.cmd', 'janos.cmd', 'LICENSE', 'README.md', 'THIRD-PARTY-NOTICES.md', 'rules\protect-rules.json') {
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
        $state['Skips'] = @($skip.Keys | Where-Object { $skip[$_] } | Sort-Object)
        Save-State $state $UserStateFile
    }
}

# ---------------------------------------------------------------- 8. extras (tasks for this account, run from the copy in $AppDir)
if ($plan.Protect) { Invoke-Step 'JanOS Protect' { [void](Set-Protect $true) } }
if ($plan.UpdateNotice) { Invoke-Step 'Update notice' { Set-UpdateNotice $true } }
if ($plan.Sound) { Invoke-Step 'Startup sound' { if (Set-StartupSound $plan.Sound) { throw 'not set' } } }
if (-not $script:DryRunMode) { [void](Update-JanOSTaskActions) }   # tasks of older versions: no terminal window at sign-in
if (-not $script:DryRunMode) { $state = Read-State $UserStateFile; $state['Skips'] = @($skip.Keys | Where-Object { $skip[$_] } | Sort-Object); Save-State $state $UserStateFile }

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ''
if ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green' }
elseif ($script:Failures) { Write-Log 'JanOS is installed, but some parts failed (see above). Run install.cmd again after fixing them.' 'Yellow' }
else { Write-Log 'JanOS is installed. Restart the PC to see the new startup. Check it any time: janos status (in a new window).' 'Green' }
Write-Log "Log: $($script:LogFile)" 'DarkGray'
exit [int]($script:Failures -gt 0)
