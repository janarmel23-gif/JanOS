# JanOS uninstaller (administrator part). Started by uninstall.ps1 with one Windows prompt; not meant to be run alone.
#   -Steps   comma list: Guard, SignIn, Icons, BootLogo, Spinner, FastStartup, Folders, DesktopTask
param([string]$Steps = '', [string]$LogFile = '', [string]$UserDesktop = '', [switch]$DryRun, [string]$Language = '')
. (Join-Path $PSScriptRoot 'common.ps1')
Set-JanOSLanguage $Language
$script:DryRunMode = [bool]$DryRun
$script:LogFile = $LogFile
if ($UserDesktop) { $DesktopDir = $UserDesktop }   # the account that ran the installer (may differ from the administrator)
$todo = @($Steps -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if (-not $DryRun -and -not (Test-Admin)) { Write-Log 'The administrator part needs administrator rights.' 'Red'; exit 1 }
$mstate = Read-State $MachineStateFile

if ($todo -contains 'Guard') {
    Invoke-Step (Get-Text 'a_guard') {
        Invoke-Change "remove the task `"$GuardTaskName`"" {
            Unregister-ScheduledTask -TaskName $GuardTaskName -Confirm:$false -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath (Join-Path $MachineDir 'guard.ps1') -Force -ErrorAction SilentlyContinue
            $mstate.Remove('Guard') | Out-Null; Save-State $mstate $MachineStateFile
        }
    }
}

if ($todo -contains 'SignIn') {
    Invoke-Step (Get-Text 'a_signin') {
        $tool = @('C:\AuthUX-backup\desinstalar.ps1', (Join-Path $DesktopDir 'tools\authux\desinstalar.ps1')) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $tool) { throw 'AuthUX uninstaller not found; use Start menu > AuthUX > "Windows default sign-in screen"' }
        Invoke-Change "put the Windows sign-in screen back ($tool -Quiet)" {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool -Quiet
            if ($LASTEXITCODE) { throw "AuthUX uninstaller ended with code $LASTEXITCODE" }
            $mstate.Remove('SignIn') | Out-Null; Save-State $mstate $MachineStateFile
        }
    }
}

if ($todo -contains 'Icons') {
    Invoke-Step (Get-Text 'step_icons') {
        $tool = Join-Path $DesktopDir 'tools\icones-sistema.ps1'
        if (-not (Test-Path -LiteralPath $tool)) { throw "the desktop's icon tool was not found ($tool)" }
        Invoke-Change 'put the Windows icons back (the desktop''s tools\icones-sistema.ps1 -Desfazer)' {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool -Desfazer | Out-Null
            if ($LASTEXITCODE) { throw "icones-sistema.ps1 -Desfazer ended with code $LASTEXITCODE" }
        }
    }
}

if ($todo -contains 'DesktopTask') {
    Invoke-Step (Get-Text 'a_desktop_task') {
        Invoke-Change "remove the Mac desktop's sign-in task `"$DesktopTask`"" {
            Unregister-ScheduledTask -TaskName $DesktopTask -Confirm:$false -ErrorAction Stop
        }
    }
}

if ($todo -contains 'BootLogo') {
    Invoke-Step (Get-Text 'a_logo') {
        $setup = [string]$mstate['HackBGRTSetup']
        if (-not $setup -or -not (Test-Path -LiteralPath $setup)) { throw 'HackBGRT setup.exe not found; run HackBGRT setup.exe and choose uninstall' }
        Invoke-Change 'remove HackBGRT (setup.exe batch uninstall); the normal logo comes back' {
            $p = Start-Process -FilePath $setup -ArgumentList 'batch uninstall' -WorkingDirectory (Split-Path -Parent $setup) -Wait -PassThru -WindowStyle Hidden
            $setupLog = Join-Path (Split-Path -Parent $setup) 'setup-log.txt'
            if ($script:LogFile -and (Test-Path -LiteralPath $setupLog)) { Copy-Item -LiteralPath $setupLog -Destination (Join-Path (Split-Path -Parent $script:LogFile) 'hackbgrt-setup-log.txt') -Force }
            if ($p.ExitCode) { throw "HackBGRT uninstall ended with code $($p.ExitCode)" }
            Remove-Item -LiteralPath (Join-Path $MachineDir 'HackBGRT') -Recurse -Force -ErrorAction SilentlyContinue
            foreach ($k in 'BootLogo', 'HackBGRTSetup') { $mstate.Remove($k) | Out-Null }
            Save-State $mstate $MachineStateFile
        }
    }
}

if ($todo -contains 'Spinner') {
    Invoke-Step (Get-Text 'a_dots') {
        $before = $mstate['SpinnerBefore']
        $what = 'show the spinning dots again (bcdedit /deletevalue {globalsettings} custom:16000069)'
        if ($before) { $what = "put custom:16000069 back to $before" }
        Invoke-Change $what {
            if ($before) { & bcdedit.exe /set '{globalsettings}' custom:16000069 $(if ($before -match '^(No|false|off|0)$') { 'false' } else { 'true' }) | Out-Null }
            else { & bcdedit.exe /deletevalue '{globalsettings}' custom:16000069 | Out-Null }
            if ($LASTEXITCODE) { throw "bcdedit ended with code $LASTEXITCODE" }
            foreach ($k in 'SpinnerSet', 'SpinnerBefore') { $mstate.Remove($k) | Out-Null }
            Save-State $mstate $MachineStateFile
        }
    }
}

if ($todo -contains 'FastStartup') {
    Invoke-Step (Get-Text 'a_fast') {
        $hib = $mstate['HibernateBefore']; $hiberboot = $mstate['HiberbootBefore']
        Invoke-Change 'put Fast Startup and hibernation back as they were' {
            $bootKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power'
            if ($null -eq $hiberboot) { Remove-ItemProperty $bootKey -Name HiberbootEnabled -ErrorAction SilentlyContinue }
            else { Set-ItemProperty $bootKey -Name HiberbootEnabled -Value ([int]$hiberboot) -Type DWord }
            if ($hib -ne 1) { & powercfg.exe /hibernate off | Out-Null }
            foreach ($k in 'FastStartupSet', 'HibernateBefore', 'HiberbootBefore') { $mstate.Remove($k) | Out-Null }
            Save-State $mstate $MachineStateFile
        }
    }
}

if ($todo -contains 'Folders') {
    Invoke-Step (Get-Text 'a_folders') {
        $to = 0
        if ($mstate.ContainsKey('FoldersBefore')) { $to = [int]$mstate['FoldersBefore'] }
        Invoke-Change "put Controlled folder access back as it was before JanOS ($to)" {
            Set-MpPreference -EnableControlledFolderAccess $to -ErrorAction Stop
            foreach ($k in 'Folders', 'FoldersBefore') { $mstate.Remove($k) | Out-Null }
            Save-State $mstate $MachineStateFile
        }
    }
}

if (-not $DryRun -and -not $script:Failures) {
    $mstate.Remove('RestorePoint') | Out-Null   # the restore point itself stays in Windows
    Save-State $mstate $MachineStateFile
    $left = Read-State $MachineStateFile
    if (-not $left.Count) { Remove-Item -LiteralPath $MachineDir -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:Failures -and -not $DryRun) { Write-Host 'Some steps failed (see above). This window closes in 15 seconds.' -ForegroundColor Yellow; Start-Sleep 15 }
exit [int]($script:Failures -gt 0)
