# JanOS installer (administrator part). Started by install.ps1 with one Windows prompt; not meant to be run alone.
#   -Steps   comma list: RestorePoint, BootLogo, Spinner, FastStartup, IconsExtra, SignIn, Guard
param([string]$Steps = '', [string]$LogFile = '', [string]$WacOS = '', [string]$Bmp = '', [switch]$DryRun)
. (Join-Path $PSScriptRoot 'common.ps1')
$script:DryRunMode = [bool]$DryRun
$script:LogFile = $LogFile
if ($WacOS) { $WacOSDir = $WacOS }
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
    Invoke-Step 'Restore point' {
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
    Invoke-Step 'Boot logo' {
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
        if ($script:DryRunMode) { Write-Log "  [dry run] would download HackBGRT $($HackBGRT.Version), check its SHA-256, copy the picture and run: setup.exe batch $cmd" 'DarkGray'; return }
        $dir = Join-Path $MachineDir 'HackBGRT'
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
    Invoke-Step 'Boot dots' {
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
    Invoke-Step 'Fast Startup' {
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
    Invoke-Step 'Mac icons (folders, system)' {
        $tool = Join-Path $WacOSDir 'tools\icones-sistema-extra.ps1'
        if (-not $script:DryRunMode -and -not (Test-Path -LiteralPath $tool)) { throw "WacOS icon tool not found ($tool)" }
        Invoke-Change 'set Mac icons on Documents, Pictures, Music, Videos and the default folder icon (WacOS tools\icones-sistema-extra.ps1)' {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool | Out-Null
            if ($LASTEXITCODE) { throw "icones-sistema-extra.ps1 ended with code $LASTEXITCODE" }
        }
    }
}

# ---------------------------------------------------------------- Mac-style sign-in screen (AuthUX, ships with WacOS)
if ($todo -contains 'SignIn') {
    Invoke-Step 'Mac-style sign-in screen' {
        if (Test-AuthUX) { Write-Log '  already in use, left as it is.' 'Green'; return }
        $tool = Join-Path $WacOSDir 'tools\authux\instalar.ps1'
        if (-not $script:DryRunMode -and -not (Test-Path -LiteralPath $tool)) { throw "AuthUX not found in WacOS ($tool)" }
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
    Invoke-Step 'Boot guard' {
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

if ($script:Failures -and -not $DryRun) { Write-Host 'Some steps failed (see above). This window closes in 15 seconds.' -ForegroundColor Yellow; Start-Sleep 15 }
exit [int]($script:Failures -gt 0)
