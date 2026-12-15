# JanOS installer (user part). Run it with install.cmd. It asks everything first, then works without stopping.
#   -BootLogo <file>    your own picture for the boot logo (PNG, JPG, BMP, GIF)
#   -DefaultLogo        use the JanOS logo even if another picture was used before
#   -Look Tahoe|Fast|Keep   desktop look (Tahoe: Liquid Glass, newest macOS look; Fast: plain, lightest)
#   -Yes                no questions, take the defaults
#   -DryRun             change nothing, only show what would be done
#   -SkipWacOS -SkipBootLogo -SkipSignIn -SkipIcons -SkipFastStartup -SkipRestorePoint   leave that part out
# Boot picture, first found: -BootLogo, assets\my-boot-logo.* (your own, never uploaded), the picture used last time,
# assets\boot-logo.png (the JanOS logo that comes with JanOS).
param(
    [string]$BootLogo = '',
    [switch]$DefaultLogo,
    [ValidateSet('', 'Tahoe', 'Fast', 'Keep')][string]$Look = '',
    [switch]$Yes, [switch]$DryRun,
    [switch]$SkipWacOS, [switch]$SkipBootLogo, [switch]$SkipSignIn, [switch]$SkipIcons, [switch]$SkipFastStartup, [switch]$SkipRestorePoint
)
. (Join-Path $PSScriptRoot 'common.ps1')
. (Join-Path $PSScriptRoot 'images.ps1')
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
if (Test-Admin) { Write-Log 'Note: install.cmd was started as administrator. It works, but WacOS is installed for the account that runs it.' 'Yellow' }

# ---------------------------------------------------------------- 1. choices (all questions first)
$state = Read-State $UserStateFile
# Parts left out: from the -Skip... options, plus (with -Yes, as janos update uses it) what was left out last time.
$skip = @{ WacOS = [bool]$SkipWacOS; BootLogo = [bool]$SkipBootLogo; SignIn = [bool]$SkipSignIn; Icons = [bool]$SkipIcons; FastStartup = [bool]$SkipFastStartup; RestorePoint = [bool]$SkipRestorePoint }
if ($Yes -and $state['Skips']) { foreach ($n in @($state['Skips'])) { if ($skip.ContainsKey([string]$n)) { $skip[[string]$n] = $true } } }
$plan = [ordered]@{ WacOS = $false; InstallWacOS = $false; Look = 'Keep'; Icons = $false; BootLogo = $false; Spinner = $true; FastStartup = -not $skip.FastStartup; SignIn = $false }

$hasWacOS = Test-WacOS
if (-not $skip.WacOS) {
    if ($hasWacOS) { $plan.WacOS = $true; Write-Log "WacOS is already installed ($WacOSDir)." 'Green' }
    else {
        Write-Host 'WacOS is the macOS-style desktop (menu bar, Dock, Finder, Spotlight, Launchpad, apps). It is separate'
        Write-Host 'software by renzyxx, free for personal, non-commercial use under its own license. JanOS downloads it'
        Write-Host 'from its official release.'
        if ($win.WacOSSupported) { $plan.InstallWacOS = Confirm-Choice 'Download and install WacOS?' $true }
        else {
            Write-Host "WacOS is made for Windows 11 22H2 or newer; on $($win.Name) parts of it may not work." -ForegroundColor Yellow
            $plan.InstallWacOS = Confirm-Choice 'Try WacOS anyway?' $false
        }
        $plan.WacOS = $plan.InstallWacOS
        if (-not $plan.InstallWacOS) { $skip.WacOS = $true }
    }
}
if ($plan.WacOS) {
    $plan.Icons = -not $skip.Icons
    # the look
    if ($Look) { $plan.Look = $Look }
    else {
        $default = Get-DefaultLook
        $keepText = $default
        if ($hasWacOS) { $keepText = 'keep ' + (Get-JanOSLook) }
        Write-Host ''
        Write-Host 'Look:  1) Tahoe - Liquid Glass and real glass, the newest macOS look'
        Write-Host '       2) Fast  - plain glass, lightest on the PC'
        Write-Host "       (WacOS keeps the glass frosted by itself on low-power PCs. Change it later: janos look tahoe|fast)"
        if ($script:AssumeYes) { $a = '' } else { $a = Read-Host "1, 2 or Enter = $keepText" }
        switch ($a.Trim()) { '1' { $plan.Look = 'Tahoe' } '2' { $plan.Look = 'Fast' } default { if ($hasWacOS) { $plan.Look = 'Keep' } else { $plan.Look = $default } } }
    }
    # the sign-in screen
    $authuxBuilds = 26100, 26120, 26200, 26300
    if (-not $skip.SignIn -and (Test-AuthUX)) { Write-Log 'Mac-style sign-in screen is already in use.' 'Green' }
    elseif (-not $skip.SignIn -and $authuxBuilds -contains $win.Build) {
        Write-Host ''
        Write-Host 'Mac-style sign-in and lock screen (AuthUX, comes with WacOS).'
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

Write-Host ''
Write-Host 'JanOS will:' -ForegroundColor White
if ($plan.RestorePoint) { Write-Host '  - make a Windows restore point first' }
if ($plan.InstallWacOS) { Write-Host '  - download and install WacOS (official release, SHA-256 checked)' }
if ($plan.WacOS) { Write-Host '  - show the battery percentage in the menu bar, hide the Windows taskbar and desktop icons at sign-in' }
if ($plan.Look -ne 'Keep') { Write-Host "  - use the $($plan.Look) look" }
if ($plan.Icons) { Write-Host '  - use Mac icons for folders, drives, Trash and file types' }
if ($plan.BootLogo) {
    Write-Host "  - show $($logo.Text) at power-on instead of the Windows logo (HackBGRT, SHA-256 checked)"
    Write-Host '  - keep the boot logo in place after Windows updates (boot guard)'
}
Write-Host '  - hide the spinning dots under the boot logo'
if ($plan.FastStartup) { Write-Host '  - turn on Fast Startup' }
if ($plan.SignIn) { Write-Host '  - use the Mac-style sign-in and lock screen' }
Write-Host '  - add the janos command (janos status, janos look, janos update) and Start menu shortcuts'
Write-Host 'Windows asks once for administrator rights (restore point, boot logo, startup, system icons).'
if (-not (Confirm-Choice 'Start?' $true)) { Write-Log 'Cancelled, nothing changed.'; exit 0 }

# ---------------------------------------------------------------- 2. WacOS
if ($plan.InstallWacOS) {
    Invoke-Step 'WacOS' {
        if ($script:DryRunMode) { Write-Log '  [dry run] would download the latest official WacOS release, check its SHA-256 and run its installer' 'DarkGray'; return }
        $rel = $null; $src = $null
        foreach ($s in $WacOSSources) {
            try { $rel = Invoke-RestMethod -UseBasicParsing -Headers $UserAgentHeader -Uri $s.Manifest -TimeoutSec 20; $src = $s; if ($rel.assets) { break } } catch { Write-Log "  $($s.Name) not reachable: $($_.Exception.Message)" 'DarkGray' }
        }
        if (-not $rel) { throw "could not reach the WacOS releases. Install it by hand from $WacOSReleasePage and run install.cmd again." }
        $asset = @($rel.assets) | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
        if (-not $asset) { throw 'the latest WacOS release has no .zip package' }
        $url = [string]$asset.browser_download_url
        if (-not $url.StartsWith($src.Origin, [StringComparison]::OrdinalIgnoreCase)) { throw "the package is not on the WacOS project ($url)" }
        if (-not ([string]$asset.digest -match '^sha256:([0-9a-fA-F]{64})$')) { throw 'the package has no SHA-256 to check' }
        $sha = $Matches[1].ToUpper()
        $zip = Join-Path $work ([IO.Path]::GetFileName([string]$asset.name))
        Write-Log "  downloading WacOS $($rel.tag_name) from $($src.Name)..."
        Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $url -OutFile $zip
        if ((Get-FileSha256 $zip) -ne $sha) { throw 'the download does not match the published SHA-256; nothing was installed' }
        Write-Log '  SHA-256 checked.' 'Green'
        $pkg = Join-Path $work 'wacos'
        Expand-Archive -LiteralPath $zip -DestinationPath $pkg -Force
        $setup = Get-ChildItem -LiteralPath $pkg -Recurse -Filter instalar.ps1 | Select-Object -First 1
        if (-not $setup) { throw 'the WacOS package has no instalar.ps1' }
        Write-Host ''
        Write-Host '  The WacOS installer asks its own questions in Portuguese:' -ForegroundColor Yellow
        Write-Host '    s = yes, n = no. "O que instalar?" -> 1 (full WacOS). "Baixar ..." = download fonts/sounds/cursor.'
        Write-Host '    "Abrir o WacOS sozinho toda vez que voce entrar no Windows?" -> s (start WacOS at every sign-in).'
        Write-Host ''
        $p = Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $setup.FullName)) -WorkingDirectory $setup.DirectoryName -Wait -PassThru -NoNewWindow
        if (-not (Test-WacOS)) { throw "the WacOS installer ended (code $($p.ExitCode)) but WacOS is not there" }
        $state['WacOSInstalledByJanOS'] = $true
        Save-State $state $UserStateFile
        Write-Log '  WacOS installed.' 'Green'
    }
    if (-not (Test-WacOS) -and -not $script:DryRunMode) { $plan.WacOS = $false; $plan.Icons = $false; $plan.SignIn = $false }
}

# ---------------------------------------------------------------- 3. WacOS settings, look, Windows taskbar at sign-in
if ($plan.WacOS) {
    Invoke-Step 'Menu bar, look and Windows taskbar' {
        $want = @{ barra_bateria_estilo = 'separado'; ocultar_windows = '1' }
        if ($plan.Look -ne 'Keep') { foreach ($k in $Looks[$plan.Look].Keys) { $want[$k] = $Looks[$plan.Look][$k] } }
        # While WacOS runs it turns auto-hide off and keeps the real choice in barra_windows_ocultar_antes.
        $autoHide = Get-TaskbarAutoHide
        $wacosChoice = Get-WacOSSetting 'barra_windows_ocultar_antes'
        if ((Get-Process WacOSShell -ErrorAction SilentlyContinue) -and $null -ne $wacosChoice) { $autoHide = ($wacosChoice -eq '1') }
        $hideIcons = (Get-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue).HideIcons
        $what = 'close WacOS, set battery % beside the battery icon, hide Windows while WacOS runs'
        if ($plan.Look -ne 'Keep') { $what += ", use the $($plan.Look) look" }
        Invoke-Change ($what + ', auto-hide the Windows taskbar, hide Windows desktop icons, start WacOS') {
            Save-WacOSBefore $state @($want.Keys)
            Save-Before $state 'TaskbarAutoHideBefore' $autoHide
            Save-Before $state 'HideIconsBefore' $hideIcons
            Save-State $state $UserStateFile
            Stop-WacOS
            Set-WacOSSettings $want
            # WacOS shows the Windows taskbar again when it closes; with auto-hide on, nothing of Windows shows at sign-in.
            # WacOS notes this (barra_windows_ocultar_antes=1) and puts auto-hide back each time it closes.
            Set-TaskbarAutoHide $true
            Set-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -Value 1 -Type DWord
            Start-WacOS
            if (Wait-WacOSSetting 'barra_windows_ocultar_antes' '1') { Write-Log '  WacOS took over the taskbar setting.' 'Green' }
            else { Write-Log '  WacOS did not confirm the taskbar setting yet (it will at the next sign-in).' 'Yellow' }
        }
    }
}

# ---------------------------------------------------------------- 4. Mac icons (the .ico files WacOS's icon tool needs)
if ($plan.Icons) {
    Invoke-Step 'Mac icons' {
        $target = Join-Path $WacOSDir 'bin\icones-sistema'
        if ($script:DryRunMode -and -not (Test-WacOS)) { Write-Log '  [dry run] would make the Mac icons from the pictures WacOS installs, then point Windows to them' 'DarkGray'; return }
        if ($script:DryRunMode) { $target = Join-Path $work 'icons-test' }
        $r = New-SystemIconSet -IconRoot (Join-Path $WacOSDir 'icones') -OutDir $target
        Write-Log ("  {0} icons made{1}" -f $r.Made, $(if ($script:DryRunMode) { " (test copy in $target)" } else { '' }))
        if ($r.Missing.Count) { throw ("no picture for: " + ($r.Missing -join ', ') + '. Icons left as they are.') }
        Invoke-Change 'point Windows to the Mac icons (WacOS tools\icones-sistema.ps1)' {
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $WacOSDir 'tools\icones-sistema.ps1') | Out-Null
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
        if ($logo.Kind -eq 'builtin' -and (Test-Path -LiteralPath $logo.Path)) {
            # the JanOS logo is drawn big and scaled to about a fifth of the screen height, like the Apple logo on a Mac
            Convert-ToBootBmp -Source $logo.Path -Path $bmp -ScreenWidth $screen.Width -ScreenHeight $screen.Height -TargetHeight ([int]($screen.Height * 0.19))
        } elseif ($logo.Kind -eq 'builtin') { New-JanOSBootLogo -Path $bmp -ScreenHeight $screen.Height }
        else { Convert-ToBootBmp -Source $logo.Path -Path $bmp -ScreenWidth $screen.Width -ScreenHeight $screen.Height }
        if (-not (Test-BootBmp $bmp)) { throw 'the picture could not be made as a 24-bit BMP' }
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
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f (Join-Path $SrcDir 'install-admin.ps1')),
        '-Steps', ($steps -join ','), '-LogFile', ('"{0}"' -f $script:LogFile), '-WacOS', ('"{0}"' -f $WacOSDir))
    if ($script:BootBmp) { $argList += @('-Bmp', ('"{0}"' -f $script:BootBmp)) }
    if ($script:DryRunMode) { $argList += '-DryRun' }
    if ((Test-Admin) -or $script:DryRunMode) { $p = Start-Process powershell -ArgumentList $argList -Wait -PassThru -NoNewWindow }
    else {
        Write-Log '  waiting for the Windows administrator prompt (click Yes)...' 'Yellow'
        $p = Start-Process powershell -ArgumentList $argList -Verb RunAs -Wait -PassThru
    }
    if ($p.ExitCode) { throw "the administrator part ended with code $($p.ExitCode) (details in $($script:LogFile))" }
}

# ---------------------------------------------------------------- 7. the janos command and Start menu shortcuts
Invoke-Step 'janos command' {
    Invoke-Change "copy JanOS to $AppDir, add the janos command and Start menu shortcuts" {
        if ($PackageDir.TrimEnd('\') -ne $AppDir.TrimEnd('\')) {
            New-Item -ItemType Directory -Force (Join-Path $AppDir 'src'), (Join-Path $AppDir 'assets') | Out-Null
            foreach ($f in 'install.cmd', 'uninstall.cmd', 'janos.cmd', 'LICENSE', 'README.md', 'THIRD-PARTY-NOTICES.md') {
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
        $path = [Environment]::GetEnvironmentVariable('Path', 'User')
        $parts = @(([string]$path) -split ';' | Where-Object { $_ })
        if ($parts -notcontains $AppDir) {
            [Environment]::SetEnvironmentVariable('Path', (@($parts) + $AppDir) -join ';', 'User')
            $state['PathAdded'] = $true
        }
        New-Item -ItemType Directory -Force $StartMenuDir | Out-Null
        $sh = New-Object -ComObject WScript.Shell
        $l = $sh.CreateShortcut((Join-Path $StartMenuDir 'JanOS status.lnk'))
        $l.TargetPath = "$env:SystemRoot\System32\cmd.exe"; $l.Arguments = ('/k "{0}" status' -f (Join-Path $AppDir 'janos.cmd')); $l.WorkingDirectory = $AppDir; $l.Save()
        $l = $sh.CreateShortcut((Join-Path $StartMenuDir 'Uninstall JanOS.lnk'))
        $l.TargetPath = Join-Path $AppDir 'uninstall.cmd'; $l.WorkingDirectory = $AppDir; $l.Save()
        $state['Shortcuts'] = $true
        $state['Version'] = $JanOSVersion
        $state['Skips'] = @($skip.Keys | Where-Object { $skip[$_] } | Sort-Object)
        Save-State $state $UserStateFile
    }
}

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ''
if ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green' }
elseif ($script:Failures) { Write-Log 'JanOS is installed, but some parts failed (see above). Run install.cmd again after fixing them.' 'Yellow' }
else { Write-Log 'JanOS is installed. Restart the PC to see the new startup. Check it any time: janos status (in a new window).' 'Green' }
Write-Log "Log: $($script:LogFile)" 'DarkGray'
exit [int]($script:Failures -gt 0)
