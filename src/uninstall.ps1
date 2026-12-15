# JanOS uninstaller (user part). Run it with uninstall.cmd. Puts back what JanOS changed, from what it noted at install.
#   -Yes  no questions (WacOS is removed only if JanOS installed it)   -DryRun  change nothing, only show
param([switch]$Yes, [switch]$DryRun)
. (Join-Path $PSScriptRoot 'common.ps1')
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

$hasWacOS = Test-WacOS
$removeWacOS = $false
if ($hasWacOS) {
    $byJanOS = [bool]$state['WacOSInstalledByJanOS']
    $removeWacOS = Confirm-Choice 'Also remove WacOS?' $byJanOS
}
if (-not (Confirm-Choice 'Undo JanOS now?' $true)) { Write-Log 'Cancelled, nothing changed.'; exit 0 }

# ---------------------------------------------------------------- 1. administrator part first (sign-in screen, icons, boot)
$steps = @()
if ($mstate['Guard']) { $steps += 'Guard' }   # first, so it can not put the boot logo back
if ($mstate['SignIn']) { $steps += 'SignIn' }
if ($state['Icons'] -and $hasWacOS) { $steps += 'Icons' }
if ($mstate['BootLogo']) { $steps += 'BootLogo' }
if ($mstate['SpinnerSet']) { $steps += 'Spinner' }
if ($mstate['FastStartupSet']) { $steps += 'FastStartup' }
if ($steps.Count) {
    Invoke-Step 'Administrator part' {
        $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f (Join-Path $SrcDir 'uninstall-admin.ps1')),
            '-Steps', ($steps -join ','), '-LogFile', ('"{0}"' -f $script:LogFile), '-WacOS', ('"{0}"' -f $WacOSDir))
        if ($script:DryRunMode) { $argList += '-DryRun' }
        if ((Test-Admin) -or $script:DryRunMode) { $p = Start-Process powershell -ArgumentList $argList -Wait -PassThru -NoNewWindow }
        else {
            Write-Log '  waiting for the Windows administrator prompt (click Yes)...' 'Yellow'
            $p = Start-Process powershell -ArgumentList $argList -Verb RunAs -Wait -PassThru
        }
        if ($p.ExitCode) { throw "the administrator part ended with code $($p.ExitCode) (details in $($script:LogFile))" }
        if (-not $script:DryRunMode) { $state.Remove('Icons') | Out-Null; Save-State $state $UserStateFile }
    }
}

# ---------------------------------------------------------------- 2. WacOS settings, Windows taskbar and desktop icons
if ($state.ContainsKey('WacOSSettingsBefore') -or $state.ContainsKey('TaskbarAutoHideBefore')) {
    Invoke-Step 'Windows taskbar and menu bar' {
        Invoke-Change 'close WacOS, put back the battery style, the taskbar auto-hide and the desktop icons as they were' {
            if ($hasWacOS) { Stop-WacOS }
            if ($state.ContainsKey('WacOSSettingsBefore') -and $hasWacOS) {
                $vals = @{}
                foreach ($p in $state['WacOSSettingsBefore'].PSObject.Properties) { $vals[$p.Name] = $p.Value }
                Set-WacOSSettings $vals
            }
            if ($state.ContainsKey('TaskbarAutoHideBefore')) { Set-TaskbarAutoHide ([bool]$state['TaskbarAutoHideBefore']) }
            if ($state.ContainsKey('HideIconsBefore')) {
                if ($null -eq $state['HideIconsBefore']) { Remove-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue }
                else { Set-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -Value ([int]$state['HideIconsBefore']) -Type DWord }
            }
            foreach ($k in 'WacOSSettingsBefore', 'TaskbarAutoHideBefore', 'HideIconsBefore') { $state.Remove($k) | Out-Null }
            Save-State $state $UserStateFile
            if ($hasWacOS -and -not $removeWacOS) { Start-WacOS }
            Write-Log '  the Windows desktop icons come back at the next sign-in.'
        }
    }
}

# ---------------------------------------------------------------- 3. WacOS itself (its own uninstaller)
if ($removeWacOS) {
    Invoke-Step 'WacOS' {
        $tool = Join-Path $WacOSDir 'tools\desinstalar.ps1'
        if (-not (Test-Path -LiteralPath $tool)) { throw "WacOS uninstaller not found ($tool)" }
        Invoke-Change 'run the WacOS uninstaller' {
            Write-Host '  The WacOS uninstaller asks in Portuguese: s = yes, n = no. "Remover o WacOS ...?" -> s.' -ForegroundColor Yellow
            Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $tool)) -Wait -NoNewWindow
            if (Test-WacOS) { Write-Log '  WacOS is still installed (the uninstaller was stopped).' 'Yellow' }
            else { $state.Remove('WacOSInstalledByJanOS') | Out-Null; Save-State $state $UserStateFile; Write-Log '  WacOS removed.' 'Green' }
        }
    }
}

# ---------------------------------------------------------------- 4. the janos command, Start menu shortcuts, saved picture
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
