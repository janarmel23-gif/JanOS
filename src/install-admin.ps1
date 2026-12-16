# JanOS installer (administrator part). Started by install.ps1 with one Windows prompt; not meant to be run alone.
#   -Steps   comma list: RestorePoint, BootLogo, Spinner, FastStartup, IconsExtra, SignIn, Guard, WindowsUpdate,
#            FoldersOn, FoldersOff, FoldersAllow (-Data: the program)
param([string]$Steps = '', [string]$LogFile = '', [string]$UserDesktop = '', [string]$Bmp = '', [string]$Data = '', [switch]$DryRun, [string]$Language = '')
. (Join-Path $PSScriptRoot 'common.ps1')
Set-JanOSLanguage $Language
$script:DryRunMode = [bool]$DryRun
$script:LogFile = $LogFile
if ($UserDesktop) { $DesktopDir = $UserDesktop }   # the account that ran the installer (may differ from the administrator)
$todo = @($Steps -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if (-not $DryRun -and -not (Test-Admin)) { Write-Log 'The administrator part needs administrator rights.' 'Red'; exit 1 }
$mstate = Read-State $MachineStateFile

# The folder that keeps HackBGRT's setup.exe for uninstall: only administrators and SYSTEM may write there,
# because that program runs with administrator rights again later.
function Initialize-MachineDir {
    New-Item -ItemType Directory -Force $MachineDir | Out-Null
    & icacls.exe $MachineDir /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
    if ($LASTEXITCODE) { throw "could not set the permissions of $MachineDir" }
}

if (-not $DryRun) { Initialize-MachineDir }

# ---------------------------------------------------------------- restore point (before anything changes)
if ($todo -contains 'RestorePoint') {
    Invoke-Step (Get-Text 'a_restore') {
        Invoke-Change 'make a Windows restore point "Before JanOS" (turns on System Protection for drive C: if it is off)' {
            $k = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'
            $freq = (Get-ItemProperty $k -Name SystemRestorePointCreationFrequency -ErrorAction SilentlyContinue).SystemRestorePointCreationFrequency
            Set-ItemProperty $k -Name SystemRestorePointCreationFrequency -Value 0 -Type DWord   # Windows allows one a day otherwise
            try {
                try { Checkpoint-Computer -Description 'Before JanOS' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop }
                catch {
                    Enable-ComputerRestore -Drive "$env:SystemDrive\" -ErrorAction Stop
                    Write-Log '  System Protection was off for drive C:; turned it on (it stays on after uninstall, with your restore points).'
                    Checkpoint-Computer -Description 'Before JanOS' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop
                }
                $mstate['RestorePoint'] = (Get-Date -Format 'yyyy-MM-dd HH:mm')
                Save-State $mstate $MachineStateFile
                Write-Log '  restore point "Before JanOS" made.' 'Green'
            } catch {
                # a safety net only: JanOS goes on without it, and says so
                Write-Log "  no restore point: $($_.Exception.Message)" 'Yellow'
            } finally {
                if ($null -eq $freq) { Remove-ItemProperty $k -Name SystemRestorePointCreationFrequency -ErrorAction SilentlyContinue }
                else { Set-ItemProperty $k -Name SystemRestorePointCreationFrequency -Value $freq -Type DWord }
            }
        }
    }
}

# ---------------------------------------------------------------- boot logo (HackBGRT)
if ($todo -contains 'BootLogo') {
    Invoke-Step (Get-Text 'a_logo') {
        $secure = $false
        try { $secure = [bool](Confirm-SecureBootUEFI -ErrorAction Stop) } catch { }
        if ($secure) {
            Write-Log '  skipped: Secure Boot is on. HackBGRT then needs a manual step at the next boot (see' 'Yellow'
            Write-Log '  https://github.com/Metabolix/HackBGRT/blob/master/shim.md). Turn Secure Boot off in the BIOS or follow that page, then run install.cmd again.' 'Yellow'
            return
        }
        if (-not $Bmp -or -not (Test-Path -LiteralPath $Bmp)) { throw 'no boot picture was made' }
        $existing = [bool]$mstate['BootLogo'] -or [bool]((& bcdedit.exe /enum firmware 2>$null) -match 'HackBGRT')
        $cmd = 'install enable-bcdedit'
        if ($existing) { $cmd = 'disable install enable-bcdedit' }
        # HackBGRT already here (a new picture with "janos logo"): its setup.exe is used again, without a download
        $dir = Join-Path $MachineDir 'HackBGRT'
        $kept = [string]$mstate['HackBGRTSetup']
        $reuse = $kept -and (Test-Path -LiteralPath $kept) -and $kept.StartsWith($dir, [StringComparison]::OrdinalIgnoreCase)
        if ($script:DryRunMode) {
            if ($reuse) { Write-Log "  [dry run] would copy the picture and run the HackBGRT already installed: setup.exe batch $cmd" 'DarkGray' }
            else { Write-Log "  [dry run] would download HackBGRT $($HackBGRT.Version), check its SHA-256, copy the picture and run: setup.exe batch $cmd" 'DarkGray' }
            return
        }
        if ($reuse) { $setup = Get-Item -LiteralPath $kept }
        else {
            $zip = Join-Path $MachineDir 'HackBGRT.zip'
            Write-Log "  downloading HackBGRT $($HackBGRT.Version)..."
            Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $HackBGRT.Url -OutFile $zip
            if ((Get-FileSha256 $zip) -ne $HackBGRT.Sha256) { Remove-Item -LiteralPath $zip -Force; throw 'the HackBGRT download does not match its SHA-256; nothing was installed' }
            Write-Log '  SHA-256 checked.' 'Green'
            if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
            Expand-Archive -LiteralPath $zip -DestinationPath $dir -Force
            Remove-Item -LiteralPath $zip -Force
            $setup = Get-ChildItem -LiteralPath $dir -Recurse -Filter setup.exe | Select-Object -First 1
            if (-not $setup) { throw 'HackBGRT has no setup.exe' }
        }
        $splash = Join-Path $setup.DirectoryName 'splash.bmp'
        Copy-Item -LiteralPath $Bmp -Destination $splash -Force
        if (-not (Select-String -LiteralPath (Join-Path $setup.DirectoryName 'config.txt') -Pattern '^\s*image=.*path=splash\.bmp' -Quiet)) { throw 'HackBGRT config.txt does not use splash.bmp' }
        Write-Log "  running HackBGRT: setup.exe batch $cmd"
        $p = Start-Process -FilePath $setup.FullName -ArgumentList "batch $cmd" -WorkingDirectory $setup.DirectoryName -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode) { throw "HackBGRT setup ended with code $($p.ExitCode) (its log: $(Join-Path $setup.DirectoryName 'setup-log.txt'))" }
        $mstate['BootLogo'] = $true
        $mstate['HackBGRTSetup'] = $setup.FullName
        Save-State $mstate $MachineStateFile
        Write-Log '  boot logo installed (Windows Boot Manager stays as the fallback).' 'Green'
    }
}

# ---------------------------------------------------------------- spinning dots
if ($todo -contains 'Spinner') {
    Invoke-Step (Get-Text 'a_dots') {
        $before = Get-BootDotsSetting
        Invoke-Change 'hide the spinning dots (bcdedit {globalsettings} custom:16000069 true)' {
            if (-not $mstate.ContainsKey('SpinnerSet')) { $mstate['SpinnerBefore'] = $before }
            & bcdedit.exe /set '{globalsettings}' custom:16000069 true | Out-Null
            if ($LASTEXITCODE) { throw "bcdedit ended with code $LASTEXITCODE" }
            $mstate['SpinnerSet'] = $true
            Save-State $mstate $MachineStateFile
        }
    }
}

# ---------------------------------------------------------------- Fast Startup
if ($todo -contains 'FastStartup') {
    Invoke-Step (Get-Text 'a_fast') {
        $powerKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Power'
        $bootKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power'
        $hib = (Get-ItemProperty $powerKey -Name HibernateEnabled -ErrorAction SilentlyContinue).HibernateEnabled
        $hiberboot = (Get-ItemProperty $bootKey -Name HiberbootEnabled -ErrorAction SilentlyContinue).HiberbootEnabled
        Invoke-Change 'turn on Fast Startup (hibernation file "reduced" if hibernation was off)' {
            if (-not $mstate.ContainsKey('FastStartupSet')) { $mstate['HibernateBefore'] = $hib; $mstate['HiberbootBefore'] = $hiberboot }
            if ($hib -ne 1) {
                & powercfg.exe /hibernate on | Out-Null
                if ($LASTEXITCODE) { throw 'this PC does not allow hibernation, so Fast Startup cannot be used' }
                & powercfg.exe /h /type reduced | Out-Null
            }
            Set-ItemProperty $bootKey -Name HiberbootEnabled -Value 1 -Type DWord
            $mstate['FastStartupSet'] = $true
            Save-State $mstate $MachineStateFile
        }
    }
}

# ---------------------------------------------------------------- Mac icons for user folders and the system folder icon
if ($todo -contains 'IconsExtra') {
    Invoke-Step (Get-Text 'a_icons') {
        $tool = Join-Path $DesktopDir 'tools\icones-sistema-extra.ps1'
        if (-not $script:DryRunMode -and -not (Test-Path -LiteralPath $tool)) { throw "the desktop's icon tool was not found ($tool)" }
        Invoke-Change 'set Mac icons on Documents, Pictures, Music, Videos and the default folder icon (the desktop''s tools\icones-sistema-extra.ps1)' {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool | Out-Null
            if ($LASTEXITCODE) { throw "icones-sistema-extra.ps1 ended with code $LASTEXITCODE" }
        }
    }
}

# ---------------------------------------------------------------- Mac-style sign-in screen (AuthUX, ships with the Mac desktop)
if ($todo -contains 'SignIn') {
    Invoke-Step (Get-Text 'a_signin') {
        if (Test-AuthUX) { Write-Log '  already in use, left as it is.' 'Green'; return }
        $tool = Join-Path $DesktopDir 'tools\authux\instalar.ps1'
        if (-not $script:DryRunMode -and -not (Test-Path -LiteralPath $tool)) { throw "AuthUX not found in the Mac desktop ($tool)" }
        Invoke-Change 'install AuthUX (makes a restore point first; escape: Ctrl+Alt+Shift+W twice)' {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool -Quiet
            if ($LASTEXITCODE) { throw "AuthUX installer ended with code $LASTEXITCODE (its log: C:\AuthUX-backup\install.log)" }
            $mstate['SignIn'] = $true
            Save-State $mstate $MachineStateFile
        }
    }
}

# ---------------------------------------------------------------- boot guard: keeps the logo and hidden dots after Windows updates
if ($todo -contains 'Guard') {
    Invoke-Step (Get-Text 'a_guard') {
        if (-not ($mstate['BootLogo'] -or $mstate['SpinnerSet'] -or $script:DryRunMode)) { Write-Log '  nothing to guard (no boot logo, dots not set).' 'DarkGray'; return }
        Invoke-Change "check the boot logo and dots at every startup and sign-in (task `"$GuardTaskName`", runs as SYSTEM)" {
            $guard = Join-Path $MachineDir 'guard.ps1'
            Copy-Item -LiteralPath (Join-Path $SrcDir 'guard.ps1') -Destination $guard -Force
            $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File "{0}"' -f $guard)
            $triggers = @((New-ScheduledTaskTrigger -AtStartup), (New-ScheduledTaskTrigger -AtLogOn))
            $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest
            $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -MultipleInstances IgnoreNew
            Register-ScheduledTask -TaskName $GuardTaskName -Action $action -Trigger $triggers -Principal $principal -Settings $settings -Description 'JanOS: keeps the boot logo first and the spinning dots hidden after Windows updates.' -Force | Out-Null
            $mstate['Guard'] = $true
            Save-State $mstate $MachineStateFile
            # one run now, so the first check is in the log right away
            Start-ScheduledTask -TaskName $GuardTaskName
            Start-Sleep -Seconds 2
            for ($i = 0; $i -lt 40 -and (Get-ScheduledTask -TaskName $GuardTaskName).State -eq 'Running'; $i++) { Start-Sleep -Milliseconds 500 }
            $last = Get-Content -LiteralPath (Join-Path $MachineDir 'guard.log') -Tail 1 -ErrorAction SilentlyContinue
            if ($last) { Write-Log "  first check: $last" 'Green' }
        }
    }
}

# ---------------------------------------------------------------- private folders (Defender Controlled folder access)
if ($todo -contains 'FoldersOn' -or $todo -contains 'FoldersOff' -or $todo -contains 'FoldersAllow') {
    Invoke-Step (Get-Text 'a_folders') {
        $now = [int](Get-MpPreference -ErrorAction Stop).EnableControlledFolderAccess
        if ($todo -contains 'FoldersOn') {
            Invoke-Change 'turn on Controlled folder access (Windows Security > Ransomware protection)' {
                if (-not $mstate.ContainsKey('FoldersBefore')) { $mstate['FoldersBefore'] = $now; Save-State $mstate $MachineStateFile }
                Set-MpPreference -EnableControlledFolderAccess Enabled -ErrorAction Stop
                $mstate['Folders'] = $true; Save-State $mstate $MachineStateFile
            }
        }
        if ($todo -contains 'FoldersOff') {
            $to = 0
            if ($mstate.ContainsKey('FoldersBefore') -and [int]$mstate['FoldersBefore'] -ne 1) { $to = [int]$mstate['FoldersBefore'] }
            Invoke-Change 'turn off Controlled folder access' {
                Set-MpPreference -EnableControlledFolderAccess $to -ErrorAction Stop
                foreach ($k in 'Folders', 'FoldersBefore') { $mstate.Remove($k) | Out-Null }
                Save-State $mstate $MachineStateFile
            }
        }
        if ($todo -contains 'FoldersAllow') {
            if (-not $Data -or -not (Test-Path -LiteralPath $Data -PathType Leaf)) { throw "program not found: $Data" }
            Invoke-Change "allow $Data to change the private folders" { Add-MpPreference -ControlledFolderAccessAllowedApplications $Data -ErrorAction Stop }
        }
    }
}

# ---------------------------------------------------------------- Windows updates (janos windows-update)
if ($todo -contains 'WindowsUpdate') {
    Invoke-Step (Get-Text 'a_winupdate') {
        if ($script:DryRunMode) { Write-Log '  [dry run] would download and install the updates Windows Update offers' 'DarkGray'; return }
        $session = New-Object -ComObject Microsoft.Update.Session
        $session.ClientApplicationID = 'JanOS'
        $found = $session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0").Updates
        $todoUpdates = New-Object -ComObject Microsoft.Update.UpdateColl
        foreach ($u in $found) {
            if ($u.InstallationBehavior.CanRequestUserInput) { Write-Log "  skipped (asks questions while installing; use Settings > Windows Update): $($u.Title)" 'Yellow'; continue }
            if (-not $u.EulaAccepted) { $u.AcceptEula() }
            [void]$todoUpdates.Add($u)
        }
        if (-not $todoUpdates.Count) { Write-Log '  Windows Update: nothing to install.' 'Green'; return }
        Write-Log "  downloading $($todoUpdates.Count) update(s)..."
        $dl = $session.CreateUpdateDownloader(); $dl.Updates = $todoUpdates
        [void]$dl.Download()
        $ready = New-Object -ComObject Microsoft.Update.UpdateColl
        foreach ($u in $todoUpdates) { if ($u.IsDownloaded) { [void]$ready.Add($u) } }
        if (-not $ready.Count) { throw 'no update could be downloaded' }
        Write-Log "  installing $($ready.Count) update(s)..."
        $inst = $session.CreateUpdateInstaller(); $inst.Updates = $ready
        $r = $inst.Install()
        $bad = 0
        for ($i = 0; $i -lt $ready.Count; $i++) {
            $code = $r.GetUpdateResult($i).ResultCode   # 2 = succeeded, 3 = succeeded with errors
            if ($code -ne 2 -and $code -ne 3) { $bad++; Write-Log "  failed (code $code): $($ready.Item($i).Title)" 'Yellow' }
            else { Write-Log "  installed: $($ready.Item($i).Title)" }
        }
        $restart = ''
        if ($r.RebootRequired) { $restart = ' Restart the PC to finish.' }
        Write-Log ("  Windows Update: {0} installed, {1} failed.{2}" -f ($ready.Count - $bad), $bad, $restart) $(if ($bad) { 'Yellow' } else { 'Green' })
        if ($bad) { throw "$bad update(s) failed" }
    }
}

if ($script:Failures -and -not $DryRun) { Write-Host 'Some steps failed (see above). This window closes in 15 seconds.' -ForegroundColor Yellow; Start-Sleep 15 }
exit [int]($script:Failures -gt 0)
