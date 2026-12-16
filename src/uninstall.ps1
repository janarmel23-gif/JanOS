# JanOS uninstaller (user part). Run it with uninstall.cmd. Puts back what JanOS changed, from what it noted at install.
#   -Yes  no questions (the Mac desktop is removed only if JanOS installed it)   -DryRun  change nothing, only show
param([switch]$Yes, [switch]$DryRun)
. (Join-Path $PSScriptRoot 'common.ps1')
. (Join-Path $PSScriptRoot 'features.ps1')
. (Join-Path $PSScriptRoot 'protect.ps1')
$script:AssumeYes = [bool]$Yes
$script:DryRunMode = [bool]$DryRun
New-Item -ItemType Directory -Force $UserDir | Out-Null
$script:LogFile = Join-Path $UserDir 'install.log'

Write-Host ''
Write-Host "  JanOS $JanOSVersion - uninstall" -ForegroundColor White
Write-Host ''
$state = Read-State $UserStateFile
$mstate = Read-State $MachineStateFile
if (-not $state.Count -and -not $mstate.Count) { Write-Log 'JanOS is not installed for this account (nothing noted to undo).' 'Yellow'; exit 0 }
Write-Log ('JanOS uninstall' + $(if ($DryRun) { ' (dry run)' } else { '' }))

$hasDesktop = Test-MacDesktop
$removeDesktop = $false
if ($hasDesktop) {
    $byJanOS = [bool]$state['DesktopInstalledByJanOS']
    $removeDesktop = Confirm-Choice 'Also remove the Mac desktop?' $byJanOS
}
if (-not (Confirm-Choice 'Undo JanOS now?' $true)) { Write-Log 'Cancelled, nothing changed.'; exit 0 }

# ---------------------------------------------------------------- 1. administrator part first (sign-in screen, icons, boot)
$steps = @()
if ($mstate['Guard']) { $steps += 'Guard' }   # first, so it can not put the boot logo back
if ($mstate['SignIn']) { $steps += 'SignIn' }
if ($state['Icons'] -and $hasDesktop) { $steps += 'Icons' }
if ($mstate['BootLogo']) { $steps += 'BootLogo' }
if ($mstate['SpinnerSet']) { $steps += 'Spinner' }
if ($mstate['FastStartupSet']) { $steps += 'FastStartup' }
if ($mstate['Folders']) { $steps += 'Folders' }
if ($steps.Count) {
    Invoke-Step 'Administrator part' {
        $code = Invoke-AdminPart 'uninstall-admin.ps1' $steps
        if ($code) { throw "the administrator part ended with code $code (details in $($script:LogFile))" }
        if (-not $script:DryRunMode) { $state.Remove('Icons') | Out-Null; Save-State $state $UserStateFile }
    }
}

# ---------------------------------------------------------------- 2. JanOS Protect and the extras (tasks, appearance, shortcuts, sound)
Invoke-Step 'JanOS Protect' { if ($state['Protect'] -or (Test-ProtectWatchRunning)) { [void](Set-Protect $false) } }
Invoke-Step 'Extras' { Remove-JanOSExtras }
$state = Read-State $UserStateFile

# ---------------------------------------------------------------- 3. desktop settings, Windows taskbar and desktop icons
if ($state.ContainsKey('DesktopSettingsBefore') -or $state.ContainsKey('TaskbarAutoHideBefore')) {
    Invoke-Step 'Windows taskbar and menu bar' {
        Invoke-Change 'close the Mac desktop, put back the battery style, the taskbar auto-hide and the desktop icons as they were' {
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
            Write-Log '  the Windows desktop icons come back at the next sign-in.'
        }
    }
}

# ---------------------------------------------------------------- 4. the Mac desktop itself (its own uninstaller)
if ($removeDesktop) {
    Invoke-Step 'Mac desktop' {
        $tool = Join-Path $DesktopDir 'tools\desinstalar.ps1'
        if (-not (Test-Path -LiteralPath $tool)) { throw "the Mac desktop's uninstaller was not found ($tool)" }
        Invoke-Change 'run the Mac desktop uninstaller' {
            Write-Host '  Its uninstaller asks in Portuguese: s = yes, n = no. "Remover ...?" -> s.' -ForegroundColor Yellow
            Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $tool)) -Wait -NoNewWindow
            if (Test-MacDesktop) { Write-Log '  The Mac desktop is still installed (the uninstaller was stopped).' 'Yellow' }
            else { $state.Remove('DesktopInstalledByJanOS') | Out-Null; Save-State $state $UserStateFile; Write-Log '  Mac desktop removed.' 'Green' }
        }
    }
}

# ---------------------------------------------------------------- 5. the janos command, Start menu shortcuts, saved picture
Invoke-Step 'janos command' {
    Invoke-Change 'remove the janos command, the Start menu shortcuts and the saved boot picture' {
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
if ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green' }
elseif ($script:Failures) { Write-Log 'Some parts could not be undone (see above). Run uninstall.cmd again after fixing them.' 'Yellow' }
else {
    Remove-Item -LiteralPath $UserStateFile -Force -ErrorAction SilentlyContinue
    # JanOS's own copy goes last, a few seconds after this window is done with it (the log stays)
    if (Test-Path -LiteralPath $AppDir) {
        Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList ('/c ping -n 6 127.0.0.1 >nul & rmdir /s /q "{0}"' -f $AppDir) -WindowStyle Hidden
    }
    Write-Log 'JanOS is removed. Restart the PC to see the normal Windows startup again.' 'Green'
}
Write-Log "Log: $($script:LogFile)" 'DarkGray'
exit [int]($script:Failures -gt 0)
