# JanOS uninstaller (user part). Run it with uninstall.cmd. Puts back what JanOS changed, from what it noted at install.
#   -Yes  no questions (the Mac desktop is removed only if JanOS installed it)   -DryRun  change nothing, only show
#   -Language en|fil|es|...  the language of the messages; by default the one used to install
param([switch]$Yes, [switch]$DryRun, [string]$Language = '')
. (Join-Path $PSScriptRoot 'common.ps1')
. (Join-Path $PSScriptRoot 'features.ps1')
. (Join-Path $PSScriptRoot 'protect.ps1')
$script:AssumeYes = [bool]$Yes
$script:DryRunMode = [bool]$DryRun
New-Item -ItemType Directory -Force $UserDir | Out-Null
$script:LogFile = Join-Path $UserDir 'install.log'

$state = Read-State $UserStateFile
$mstate = Read-State $MachineStateFile
if ($Language) { Set-JanOSLanguage $Language } elseif ($state['Language']) { Set-JanOSLanguage ([string]$state['Language']) } else { Set-JanOSLanguage 'en' }
Write-Host ''
Write-Host ('  ' + (Get-Text 'u_header' $JanOSVersion)) -ForegroundColor White
Write-Host ''
if (-not $state.Count -and -not $mstate.Count) { Write-Log (Get-Text 'u_none') 'Yellow'; exit 0 }
Write-Log ('JanOS uninstall' + $(if ($DryRun) { ' (dry run)' } else { '' }))

$hasDesktop = Test-MacDesktop
$removeDesktop = $false
if ($hasDesktop) {
    $byJanOS = [bool]$state['DesktopInstalledByJanOS']
    $removeDesktop = Confirm-Choice (Get-Text 'q_u_desktop') $byJanOS
}
if (-not (Confirm-Choice (Get-Text 'q_u_undo') $true)) { Write-Log (Get-Text 'cancelled'); exit 0 }

# ---------------------------------------------------------------- 1. administrator part first (sign-in screen, icons, boot)
$steps = @()
if ($mstate['Guard']) { $steps += 'Guard' }   # first, so it can not put the boot logo back
if ($mstate['SignIn']) { $steps += 'SignIn' }
if (($state['Icons'] -or (Test-MacIconsOn)) -and $hasDesktop) { $steps += 'Icons' }
if ($mstate['BootLogo']) { $steps += 'BootLogo' }
if ($mstate['SpinnerSet']) { $steps += 'Spinner' }
if ($mstate['FastStartupSet']) { $steps += 'FastStartup' }
if ($mstate['Folders']) { $steps += 'Folders' }
# the steps below, for JanOSSetup.exe's progress bar (3 = JanOS Protect, extras and the janos command)
Add-SetupStep (3 + [int][bool]$steps.Count + [int]$removeDesktop +
    [int]($state.ContainsKey('DesktopSettingsBefore') -or $state.ContainsKey('TaskbarAutoHideBefore')))
if ($steps.Count) {
    Invoke-Step (Get-Text 'step_admin') {
        $code = Invoke-AdminPart 'uninstall-admin.ps1' $steps
        if ($code) { throw "the administrator part ended with code $code (details in $($script:LogFile))" }
        if (-not $script:DryRunMode) { $state.Remove('Icons') | Out-Null; Save-State $state $UserStateFile }
    }
}

# ---------------------------------------------------------------- 2. JanOS Protect and the extras (tasks, appearance, shortcuts, sound)
Invoke-Step (Get-Text 'step_protect') { if ($state['Protect'] -or (Test-ProtectWatchRunning)) { [void](Set-Protect $false) } }
Invoke-Step (Get-Text 'step_extras') { Remove-JanOSExtras }
$state = Read-State $UserStateFile

# ---------------------------------------------------------------- 3. desktop settings, Windows taskbar and desktop icons
if ($state.ContainsKey('DesktopSettingsBefore') -or $state.ContainsKey('TaskbarAutoHideBefore')) {
    Invoke-Step (Get-Text 'step_u_taskbar') {
        Invoke-Change (Get-Text 'do_u_taskbar') {
            if ($hasDesktop) { Stop-MacDesktop }
            if ($state.ContainsKey('DesktopSettingsBefore') -and $hasDesktop) {
                $vals = @{}
                foreach ($p in $state['DesktopSettingsBefore'].PSObject.Properties) { $vals[$p.Name] = $p.Value }
                Set-DesktopSettings $vals
            }
            if ($state.ContainsKey('TaskbarAutoHideBefore')) { Set-TaskbarAutoHide ([bool]$state['TaskbarAutoHideBefore']) }
            if ($state.ContainsKey('HideIconsBefore')) {
                if ($null -eq $state['HideIconsBefore']) { Remove-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue }
                else { Set-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -Value ([int]$state['HideIconsBefore']) -Type DWord }
            }
            foreach ($k in 'DesktopSettingsBefore', 'TaskbarAutoHideBefore', 'HideIconsBefore') { $state.Remove($k) | Out-Null }
            Save-State $state $UserStateFile
            if ($hasDesktop -and -not $removeDesktop) { Start-MacDesktop }
            Write-Log ('  ' + (Get-Text 'u_icons_later'))
        }
    }
}

# ---------------------------------------------------------------- 4. the Mac desktop itself (its own uninstaller)
if ($removeDesktop) {
    Invoke-Step (Get-Text 'step_desktop') {
        $tool = Join-Path $DesktopDir 'tools\desinstalar.ps1'
        if (-not (Test-Path -LiteralPath $tool)) { throw "the Mac desktop's uninstaller was not found ($tool)" }
        Invoke-Change (Get-Text 'do_u_desktop') {
            Invoke-DesktopUninstaller $tool
            $state.Remove('DesktopInstalledByJanOS') | Out-Null; Save-State $state $UserStateFile
            Write-Log ('  ' + (Get-Text 'u_desktop_removed')) 'Green'
        }
    }
}

# ---------------------------------------------------------------- 5. the janos command, Start menu shortcuts, saved picture
Invoke-Step (Get-Text 'step_janos') {
    Invoke-Change (Get-Text 'do_u_janos') {
        $path = [string][Environment]::GetEnvironmentVariable('Path', 'User')
        $parts = @($path -split ';' | Where-Object { $_ })
        if ($parts -contains $AppDir) { [Environment]::SetEnvironmentVariable('Path', (@($parts | Where-Object { $_ -ne $AppDir }) -join ';'), 'User') }
        Remove-Item -LiteralPath $StartMenuDir -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $SavedLogo -Force -ErrorAction SilentlyContinue
        foreach ($k in 'PathAdded', 'Shortcuts') { $state.Remove($k) | Out-Null }
        Save-State $state $UserStateFile
    }
}

Write-Host ''
if ($script:DryRunMode) { Write-Log (Get-Text 'done_dry') 'Green' }
elseif ($script:Failures) { Write-Log (Get-Text 'u_partial') 'Yellow' }
else {
    Remove-Item -LiteralPath $UserStateFile -Force -ErrorAction SilentlyContinue
    # JanOS's own copy goes last, a few seconds after this window is done with it (the log stays)
    if (Test-Path -LiteralPath $AppDir) {
        Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList ('/c ping -n 6 127.0.0.1 >nul & rmdir /s /q "{0}"' -f $AppDir) -WindowStyle Hidden
    }
    Write-Log (Get-Text 'u_done') 'Green'
}
Write-Log (Get-Text 'log' $script:LogFile) 'DarkGray'
exit [int]($script:Failures -gt 0)
