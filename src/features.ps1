# JanOS - what the janos command manages after install: boot logo, update notice, light/dark appearance, automatic
# look, Mac keyboard shortcuts, startup sound, export/import of settings, doctor and report.
# Dot-sourced after common.ps1 and images.ps1. Plain ASCII on purpose (PS 5.1 + no BOM).

$TaskNames = [ordered]@{
    Update     = 'JanOS Update Check'
    Appearance = 'JanOS Appearance'
    Look       = 'JanOS Automatic Look'
    Sound      = 'JanOS Startup Sound'
    Watch      = 'JanOS Page Watch'
}
$SoundFile = Join-Path $UserDir 'startup-sound.wav'
$PersonalizeKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$PowerToysDir = Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys'
$KbmConfigFile = Join-Path $PowerToysDir 'Keyboard Manager\default.json'
$PowerToysSettingsFile = Join-Path $PowerToysDir 'settings.json'

# Mac shortcuts: Alt sits where Command is on a Mac keyboard, so Alt+key does what Ctrl+key does on Windows.
# PowerToys Keyboard Manager key codes: 18 = Alt, 17 = Ctrl, 16 = Shift, 115 = F4, a letter = its capital ASCII code.
$MacShortcuts = @(
    @{ From = '18;67'; To = '17;67'; Text = 'Alt+C copy' },
    @{ From = '18;86'; To = '17;86'; Text = 'Alt+V paste' },
    @{ From = '18;88'; To = '17;88'; Text = 'Alt+X cut' },
    @{ From = '18;90'; To = '17;90'; Text = 'Alt+Z undo' },
    @{ From = '18;16;90'; To = '17;89'; Text = 'Alt+Shift+Z redo' },
    @{ From = '18;65'; To = '17;65'; Text = 'Alt+A select all' },
    @{ From = '18;83'; To = '17;83'; Text = 'Alt+S save' },
    @{ From = '18;70'; To = '17;70'; Text = 'Alt+F find' },
    @{ From = '18;87'; To = '17;87'; Text = 'Alt+W close tab' },
    @{ From = '18;84'; To = '17;84'; Text = 'Alt+T new tab' },
    @{ From = '18;78'; To = '17;78'; Text = 'Alt+N new' },
    @{ From = '18;80'; To = '17;80'; Text = 'Alt+P print' },
    @{ From = '18;82'; To = '17;82'; Text = 'Alt+R reload' },
    @{ From = '18;81'; To = '18;115'; Text = 'Alt+Q quit (Alt+F4)' }
)

# ---------------------------------------------------------------- scheduled tasks for this account (no administrator)
function Get-JanOSScript {
    $installed = Join-Path $AppDir 'src\janos.ps1'
    if (Test-Path -LiteralPath $installed) { return $installed }
    return (Join-Path $SrcDir 'janos.ps1')
}

function Get-CurrentUserId { [Security.Principal.WindowsIdentity]::GetCurrent().Name }

# -Delay (e.g. PT3M): work that can wait keeps out of the way of the sign-in, when the desktop and apps start.
function New-LogonTrigger {
    param([string]$Delay = '')
    $t = New-ScheduledTaskTrigger -AtLogOn -User (Get-CurrentUserId)
    if ($Delay) { $t.Delay = $Delay }
    return $t
}

# Runs "janos <Arguments>" hidden, as this account, at the given triggers.
# ---------------------------------------------------------------- small native programs, built on this PC
# JanOS ships no compiled program: JanOSRun.exe and JanOSProtect.exe are built from src\*.cs with the C# compiler of
# .NET Framework 4, which comes with Windows. Without it, JanOS uses PowerShell for the same work.
$JanOSBinDir = Join-Path $UserDir 'bin'
$RunExe = Join-Path $JanOSBinDir 'JanOSRun.exe'

function Get-CSharpCompiler {
    foreach ($fw in 'Framework64', 'Framework') {
        $c = Join-Path $env:WINDIR "Microsoft.NET\$fw\v4.0.30319\csc.exe"
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

# Builds bin\<Name>.exe from src\<Name>.cs when it is missing or its source changed (checked by the SHA-256 noted next
# to it). -BeforeReplace runs before a running copy is replaced. -Define sets C# conditional symbols (/define).
# Returns $true when the program is ready.
function Build-JanOSProgram {
    param([string]$Name, [string[]]$References = @(), [scriptblock]$BeforeReplace, [string[]]$Define = @())
    $exe = Join-Path $JanOSBinDir "$Name.exe"
    $src = Join-Path $SrcDir "$Name.cs"
    if (-not (Test-Path -LiteralPath $src)) { return (Test-Path -LiteralPath $exe) }
    $hash = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
    $note = "$exe.source"
    if ((Test-Path -LiteralPath $exe) -and (Test-Path -LiteralPath $note) -and (Get-Content -LiteralPath $note -Raw).Trim() -eq $hash) { return $true }
    $csc = Get-CSharpCompiler
    if (-not $csc) { return $false }
    New-Item -ItemType Directory -Force $JanOSBinDir | Out-Null
    $tmp = "$exe.new"
    $refs = @($References | ForEach-Object { "/reference:$_" }) + @($Define | ForEach-Object { "/define:$_" })
    # 1701/1702: the Windows .winmd files name other versions of the .NET facades; harmless, as in every .NET build
    if ($References.Count) { $refs += '/nowarn:1701,1702' }
    $out = & $csc /nologo /target:winexe /optimize+ /platform:anycpu "/out:$tmp" @refs $src 2>&1
    if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $tmp)) { Write-Log "could not build $Name.exe: $($out -join ' ')" 'Yellow'; return $false }
    if ($BeforeReplace) { & $BeforeReplace }
    # a program just stopped can hold its file for a moment; one still running keeps the old copy until it next starts
    for ($try = 1; $try -le 15; $try++) {
        try { Move-Item -LiteralPath $tmp -Destination $exe -Force -ErrorAction Stop; break }
        catch {
            if ($try -lt 15) { Start-Sleep -Milliseconds 200; continue }
            Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
            Write-Log "$Name.exe is in use: the new one is built the next time it starts" 'Yellow'
            return (Test-Path -LiteralPath $exe)
        }
    }
    Set-Content -LiteralPath $note -Value $hash -Encoding ASCII
    return $true
}

# The tasks start janos through JanOSRun.exe, so no terminal window shows; PowerShell directly if it cannot be built.
function Register-JanOSTask {
    param([string]$Name, [string]$Arguments, [object[]]$Triggers, [string]$Description, [switch]$NoTimeLimit, [switch]$WhenIdle)
    if (Build-JanOSProgram 'JanOSRun') {
        $action = New-ScheduledTaskAction -Execute $RunExe -Argument ('"{0}" {1}' -f (Get-JanOSScript), $Arguments)
    } else {
        $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File "{0}" {1}' -f (Get-JanOSScript), $Arguments)
    }
    $principal = New-ScheduledTaskPrincipal -UserId (Get-CurrentUserId) -LogonType Interactive -RunLevel Limited
    $limit = New-TimeSpan -Minutes 5
    if ($NoTimeLimit) { $limit = New-TimeSpan -Seconds 0 }          # 0 = runs as long as the user is signed in
    elseif ($WhenIdle) { $limit = New-TimeSpan -Hours 2 }
    $opt = @{ AllowStartIfOnBatteries = $true; DontStopIfGoingOnBatteries = $true; StartWhenAvailable = $true; ExecutionTimeLimit = $limit; MultipleInstances = 'IgnoreNew' }
    # an awake PC nobody is using: waits up to 4 hours for 10 idle minutes, and stops when the user comes back
    if ($WhenIdle) { $opt += @{ RunOnlyIfIdle = $true; IdleDuration = (New-TimeSpan -Minutes 10); IdleWaitTimeout = (New-TimeSpan -Hours 4) } }
    $settings = New-ScheduledTaskSettingsSet @opt
    if ($WhenIdle) { $settings.IdleSettings.StopOnIdleEnd = $true; $settings.IdleSettings.RestartOnIdle = $false }
    Register-ScheduledTask -TaskName $Name -Action $action -Trigger $Triggers -Principal $principal -Settings $settings -Description $Description -Force | Out-Null
}

# Tasks registered by JanOS 1.2.0 and older start PowerShell directly, which shows a terminal window at sign-in.
function Get-OldStyleJanOSTasks {
    @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
        $_.TaskName -like 'JanOS*' -and $_.TaskName -ne $GuardTaskName -and $_.Actions.Count -eq 1 -and
        $_.Actions[0].Execute -eq 'powershell.exe' -and $_.Actions[0].Arguments -match '\\janos\.ps1" (.+)$'
    })
}

# Moves them to JanOSRun.exe, keeping their triggers and settings. Returns how many were moved.
function Update-JanOSTaskActions {
    $old = Get-OldStyleJanOSTasks
    if (-not $old.Count -or -not (Build-JanOSProgram 'JanOSRun')) { return 0 }
    $n = 0
    foreach ($t in $old) {
        if ($t.Actions[0].Arguments -notmatch '\\janos\.ps1" (.+)$') { continue }
        $action = New-ScheduledTaskAction -Execute $RunExe -Argument ('"{0}" {1}' -f (Get-JanOSScript), $Matches[1])
        Set-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath -Action $action -ErrorAction SilentlyContinue | Out-Null
        if ($?) { $n++ }
    }
    return $n
}

function Test-JanOSTask { param([string]$Name) [bool](Get-ScheduledTask -TaskName $Name -ErrorAction SilentlyContinue) }

function Unregister-JanOSTask {
    param([string]$Name)
    if (Test-JanOSTask $Name) { Unregister-ScheduledTask -TaskName $Name -Confirm:$false }
}

# ---------------------------------------------------------------- notifications
# JanOS keeps its own notices in notices.txt too, for Notification Center in JanOS Desktop (newest last, at most 40):
# time (ticks) TAB app TAB title TAB text TAB what a click opens.
function Add-JanOSNotice {
    param([string]$Title, [string]$Text)
    try {
        $app = 'JanOS'; $open = 'settings:update'
        if ($Title -match 'Protect') { $app = 'JanOS Protect'; $open = 'settings:protect' }
        elseif ($Title -match 'Windows update') { $app = 'Windows Update'; $open = 'settings:winupdate' }
        elseif ($Title -match 'page you watch') { $app = 'Page Watch'; $open = '' }
        $file = Join-Path $UserDir 'notices.txt'
        if (-not (Test-Path $UserDir)) { [void](New-Item -ItemType Directory -Path $UserDir -Force) }
        $clean = { param($s) ([string]$s) -replace "[`t`r`n]", ' ' }
        $line = "{0}`t{1}`t{2}`t{3}`t{4}" -f (Get-Date).Ticks, $app, (& $clean $Title), (& $clean $Text), $open
        $lines = @(); if (Test-Path $file) { $lines = @(Get-Content -LiteralPath $file -Encoding UTF8 | Where-Object { $_ }) }
        $lines = @($lines) + $line
        if ($lines.Count -gt 60) { $lines = $lines[($lines.Count - 40)..($lines.Count - 1)] }
        [IO.File]::WriteAllLines($file, [string[]]$lines, (New-Object Text.UTF8Encoding $false))
    } catch { Write-Verbose "notice not kept: $($_.Exception.Message)" }
}

function Show-JanOSToast {
    param([string]$Title, [string]$Text)
    Add-JanOSNotice $Title $Text
    # JanOS Desktop shows its own banner for a new line in notices.txt (unless banners=0)
    if ((Test-JanOSDesktopRunning) -and (Get-JanOSDesktopSetting 'banners') -ne '0') { return $true }
    try {
        $null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
        $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
        $xml.LoadXml(('<toast><visual><binding template="ToastGeneric"><text>{0}</text><text>{1}</text></binding></visual></toast>' -f
                [Security.SecurityElement]::Escape($Title), [Security.SecurityElement]::Escape($Text)))
        # Windows PowerShell's own app id, so the notice shows without registering an app
        $appId = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId).Show((New-Object Windows.UI.Notifications.ToastNotification $xml))
        return $true
    } catch { return $false }
}

# ---------------------------------------------------------------- updates
function Test-NewerVersion {
    param([string]$Latest, [string]$Current)
    try { return ([version]$Latest -gt [version]$Current) } catch { return ($Latest -ne $Current) }
}

# janos update check: says whether a newer release is out. With -Notify (the weekly task) it only shows a notice.
function Invoke-UpdateCheck {
    param([switch]$Notify)
    try { $rel = Get-JanOSRelease }
    catch {
        if (-not $Notify) { Write-Log "Could not check for a JanOS update: $($_.Exception.Message)" 'Yellow' }
        return 1
    }
    $newer = Test-NewerVersion $rel.Version $JanOSVersion
    # the Mac desktop's updates come through JanOS too: a new official build is a notice like a JanOS release.
    # Not with JanOS Desktop: it is part of JanOS, and the Mac desktop is not used then.
    $desk = $null
    if ((Test-MacDesktop) -and $Notify -and (Get-DesktopChoice) -ne 'janos') {
        $d = Get-MacDesktopRelease
        if ($d -and (Test-NewerBuild $d.Tag (Get-MacDesktopBuild))) { $desk = $d.Tag }
    }
    if ($Notify -and $desk) {
        $state = Read-State $UserStateFile
        if ($state['DesktopUpdateNotified'] -ne $desk) {
            [void](Show-JanOSToast "Mac desktop $desk is available" 'JanOS installs it and keeps your settings. Open JanOS Update in the Start menu, or run: janos update')
            $state['DesktopUpdateNotified'] = $desk
            Save-State $state $UserStateFile
        }
    }
    if ($Notify) {
        # once per new release, and again each week while it is not installed
        $state = Read-State $UserStateFile
        $last = $null
        if ($state['UpdateNotifiedAt']) { try { $last = [datetime]::Parse([string]$state['UpdateNotifiedAt'], [Globalization.CultureInfo]::InvariantCulture) } catch { } }
        if ($newer -and ($state['UpdateNotified'] -ne $rel.Version -or -not $last -or ((Get-Date) - $last).TotalDays -ge 7)) {
            [void](Show-JanOSToast "JanOS $($rel.Version) is available" "You have $JanOSVersion. To install it, open PowerShell and run: janos update")
            $state['UpdateNotified'] = $rel.Version
            $state['UpdateNotifiedAt'] = (Get-Date).ToString('s', [Globalization.CultureInfo]::InvariantCulture)
            Save-State $state $UserStateFile
        }
        return 0
    }
    if ($newer) { Write-Host "JanOS $($rel.Version) is available (this is $JanOSVersion). To install it: janos update" -ForegroundColor Yellow }
    else { Write-Host "JanOS $JanOSVersion is up to date." -ForegroundColor Green }
    return 0
}

function Set-UpdateNotice {
    param([bool]$On)
    $state = Read-State $UserStateFile
    if ($On) {
        Invoke-Change "check for a new JanOS release at sign-in and every day, and show a notice (task `"$($TaskNames.Update)`"; it installs nothing by itself)" {
            Register-JanOSTask $TaskNames.Update 'update check -Notify' @((New-LogonTrigger 'PT3M'), (New-ScheduledTaskTrigger -Daily -At '12:00')) 'JanOS: shows a notice when a new JanOS release is out (checked at sign-in and every day). It installs nothing by itself.'
            $state['UpdateNotice'] = $true
            Save-State $state $UserStateFile
        }
    } else {
        Invoke-Change 'stop the update notice' {
            Unregister-JanOSTask $TaskNames.Update
            $state.Remove('UpdateNotice') | Out-Null
            Save-State $state $UserStateFile
        }
    }
}

# ---------------------------------------------------------------- boot logo
# janos logo <picture> | default: a new boot picture without running the whole installer again.
function Set-JanOSBootLogo {
    param([string]$Picture, [switch]$Inner)
    if (-not $Picture) { Write-Host 'Use: janos logo "C:\path\to\picture.png"   or   janos logo default'; return 1 }
    $win = Get-WindowsInfo
    if (-not $win.Uefi) { Write-Log 'This PC starts in Legacy BIOS mode; the boot logo needs UEFI.' 'Yellow'; return 1 }
    if (Test-BitLockerOn) { Write-Log 'BitLocker is on; changing the boot loader would ask for the recovery key. Turn it off first.' 'Yellow'; return 1 }
    $default = $Picture -eq 'default'
    if (-not $default -and -not (Test-Path -LiteralPath $Picture -PathType Leaf)) { Write-Log "Picture not found: $Picture" 'Red'; return 1 }
    $screen = Get-ScreenSize
    $bmp = Join-Path $env:TEMP ('janos-logo-' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.bmp')
    try {
        if ($default) { New-BootBmp -Source (Join-Path $PackageDir 'assets\boot-logo.png') -Kind builtin -Path $bmp -ScreenWidth $screen.Width -ScreenHeight $screen.Height }
        else { New-BootBmp -Source $Picture -Kind own -Path $bmp -ScreenWidth $screen.Width -ScreenHeight $screen.Height }
        Write-Log ('Boot logo: ' + $(if ($default) { 'the JanOS logo' } else { (Resolve-Path -LiteralPath $Picture).Path }))
        $m = Read-State $MachineStateFile
        $steps = @('BootLogo')
        if (-not $m['Guard']) { $steps += 'Guard' }
        $code = Invoke-AdminPart 'install-admin.ps1' $steps -Bmp $bmp
        if ($code) { Write-Log "The boot logo was not changed (details in $($script:LogFile))." 'Red'; return 1 }
        if (-not $script:DryRunMode) {
            if ($default) { Remove-Item -LiteralPath $SavedLogo -Force -ErrorAction SilentlyContinue }
            else { New-Item -ItemType Directory -Force $UserDir | Out-Null; Copy-Item -LiteralPath $bmp -Destination $SavedLogo -Force }
        }
        if ($Inner) { }
        elseif ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green' }
        else { Write-Log 'Boot logo changed. Restart the PC to see it.' 'Green' }
        return 0
    } finally { Remove-Item -LiteralPath $bmp -Force -ErrorAction SilentlyContinue }
}

# ---------------------------------------------------------------- light and dark appearance
function ConvertTo-TimeOfDay {
    param([string]$Text)
    if ($Text -notmatch '^([01]?\d|2[0-3]):([0-5]\d)$') { throw "not a time: '$Text' (use 24-hour time, for example 07:00 or 19:30)" }
    return (New-TimeSpan -Hours ([int]$Matches[1]) -Minutes ([int]$Matches[2]))
}

# Light from $Light until $Dark, dark the rest of the day (also when dark starts before light, like a night shift).
function Get-AppearanceForTime {
    param([TimeSpan]$Now, [TimeSpan]$Light, [TimeSpan]$Dark)
    if ($Light -lt $Dark) { if ($Now -ge $Light -and $Now -lt $Dark) { return 'Light' } else { return 'Dark' } }
    if ($Now -ge $Dark -and $Now -lt $Light) { return 'Dark' }
    return 'Light'
}

function Get-WindowsAppearance {
    $v = (Get-ItemProperty $PersonalizeKey -Name AppsUseLightTheme -ErrorAction SilentlyContinue).AppsUseLightTheme
    if ($v -eq 0) { return 'Dark' }
    return 'Light'
}

function Send-ThemeChange {
    if (-not ('JanOSSettingChange' -as [type])) {
        Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class JanOSSettingChange {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, UIntPtr w, string l, uint flags, uint timeout, out UIntPtr result);
  public static void Send(string what) { UIntPtr r; SendMessageTimeout((IntPtr)0xffff, 0x1A, UIntPtr.Zero, what, 2, 3000, out r); }
}
'@
    }
    [JanOSSettingChange]::Send('ImmersiveColorSet')
}

# ---------------------------------------------------------------- Mac accent color (janos accent)
# The accent colors of a Mac (System Settings > Appearance > Accent color), as Windows' own accent color: Settings,
# buttons, links, selections and the Start menu use it. The Windows values from before are noted once, for default
# and for uninstall. Windows' automatic accent (picked from the wallpaper) is turned off while one is chosen.
$MacAccents = [ordered]@{
    blue = @(0, 122, 255); purple = @(175, 82, 222); pink = @(255, 45, 85); red = @(255, 59, 48)
    orange = @(255, 149, 0); yellow = @(255, 204, 0); green = @(52, 199, 89); graphite = @(142, 142, 147)
}
$AccentKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent'
$DwmKey = 'HKCU:\Software\Microsoft\Windows\DWM'
$DesktopColorKey = 'HKCU:\Control Panel\Desktop'
$AccentValues = @(
    @{ Path = $AccentKey; Name = 'AccentPalette'; Type = 'Binary' }, @{ Path = $AccentKey; Name = 'AccentColorMenu'; Type = 'DWord' },
    @{ Path = $AccentKey; Name = 'StartColorMenu'; Type = 'DWord' }, @{ Path = $DwmKey; Name = 'AccentColor'; Type = 'DWord' },
    @{ Path = $DwmKey; Name = 'ColorizationColor'; Type = 'DWord' }, @{ Path = $DwmKey; Name = 'ColorizationAfterglow'; Type = 'DWord' },
    @{ Path = $DesktopColorKey; Name = 'AutoColorization'; Type = 'String' }
)

# The 8 shades Windows keeps for an accent (3 lighter, the color, 3 darker, a gray), as R,G,B,0 bytes.
function Get-AccentPalette {
    param([int[]]$Rgb)
    $mix = { param($c, $to, $f) [byte][math]::Round($c + ($to - $c) * $f) }
    $shades = @(@(255, 0.6), @(255, 0.4), @(255, 0.2), @(0, 0), @(0, 0.2), @(0, 0.4), @(0, 0.6))
    $bytes = New-Object System.Collections.Generic.List[byte]
    foreach ($s in $shades) { foreach ($c in $Rgb) { $bytes.Add((& $mix $c $s[0] $s[1])) }; $bytes.Add(0) }
    foreach ($b in 0x88, 0x88, 0x88, 0) { $bytes.Add([byte]$b) }
    return , $bytes.ToArray()
}

# a color as the signed DWORD Windows stores: alpha, then the bytes in the order given (ABGR for accents, ARGB for DWM)
function ConvertTo-ColorDword {
    param([int]$Alpha, [int]$A, [int]$B, [int]$C)
    [int]((([long]$Alpha -shl 24) -bor ([long]$A -shl 16) -bor ([long]$B -shl 8) -bor [long]$C) - 0x100000000)
}
function ConvertTo-Abgr { param([byte[]]$Rgb) ConvertTo-ColorDword 0xFF $Rgb[2] $Rgb[1] $Rgb[0] }

function Set-MacAccent {
    param([string]$Color)
    $c = $Color.ToLower()
    $state = Read-State $UserStateFile
    if ($c -eq 'default' -or $c -eq 'off') {
        if (-not $state['AccentBefore']) { Write-Host 'The accent color is already the Windows one.'; return 0 }
        Invoke-Change 'put the Windows accent color back as it was' {
            foreach ($p in $state['AccentBefore'].PSObject.Properties) {
                $path, $name = $p.Name -split '\|', 2
                $t = $AccentValues | Where-Object { $_.Path -eq $path -and $_.Name -eq $name } | Select-Object -First 1
                if ($null -eq $p.Value) { Remove-ItemProperty -Path $path -Name $name -ErrorAction SilentlyContinue }
                elseif ($t.Type -eq 'Binary') { Set-ItemProperty -Path $path -Name $name -Value ([Convert]::FromBase64String([string]$p.Value)) -Type Binary }
                else { Set-ItemProperty -Path $path -Name $name -Value $p.Value -Type $t.Type }
            }
            foreach ($k in 'AccentBefore', 'Accent') { $state.Remove($k) | Out-Null }
            Save-State $state $UserStateFile
            Send-ThemeChange
            Write-Log 'Accent color: Windows, as before.' 'Green'
        }
        return 0
    }
    if (-not $MacAccents.Contains($c)) {
        $now = if ($state['Accent']) { $state['Accent'] } else { 'the Windows one' }
        Write-Host "Use: janos accent $($MacAccents.Keys -join '|')|default   (now: $now)"
        return [int]($Color -ne '')
    }
    $rgb = [byte[]]$MacAccents[$c]
    $palette = Get-AccentPalette $rgb
    $base = ConvertTo-Abgr $rgb
    $start = ConvertTo-Abgr ([byte[]]$palette[20..22])     # the second darker shade, as Windows uses for Start
    $argb = ConvertTo-ColorDword 0xC4 $rgb[0] $rgb[1] $rgb[2]
    Invoke-Change "use the Mac $c accent color in Windows (Settings, buttons, links, selections, Start)" {
        if (-not $state['AccentBefore']) {
            $before = [ordered]@{}
            foreach ($v in $AccentValues) {
                $old = (Get-ItemProperty -Path $v.Path -Name $v.Name -ErrorAction SilentlyContinue).($v.Name)
                if ($null -ne $old -and $v.Type -eq 'Binary') { $old = [Convert]::ToBase64String([byte[]]$old) }
                $before["$($v.Path)|$($v.Name)"] = $old
            }
            $state['AccentBefore'] = [pscustomobject]$before
        }
        foreach ($k in $AccentKey, $DwmKey) { if (-not (Test-Path $k)) { New-Item -Path $k -Force | Out-Null } }
        Set-ItemProperty -Path $AccentKey -Name AccentPalette -Value $palette -Type Binary
        Set-ItemProperty -Path $AccentKey -Name AccentColorMenu -Value $base -Type DWord
        Set-ItemProperty -Path $AccentKey -Name StartColorMenu -Value $start -Type DWord
        Set-ItemProperty -Path $DwmKey -Name AccentColor -Value $base -Type DWord
        Set-ItemProperty -Path $DwmKey -Name ColorizationColor -Value $argb -Type DWord
        Set-ItemProperty -Path $DwmKey -Name ColorizationAfterglow -Value $argb -Type DWord
        Set-ItemProperty -Path $DesktopColorKey -Name AutoColorization -Value '0' -Type String
        $state['Accent'] = $c
        Save-State $state $UserStateFile
        Send-ThemeChange
        Write-Log "Accent color: $c." 'Green'
    }
    return 0
}

# Light or Dark for Windows and apps, right away. The values from before JanOS are noted once, for uninstall.
function Set-WindowsAppearance {
    param([string]$Mode)
    $state = Read-State $UserStateFile
    if (-not $state.ContainsKey('AppearanceBefore')) {
        $p = Get-ItemProperty $PersonalizeKey -ErrorAction SilentlyContinue
        $state['AppearanceBefore'] = [pscustomobject]@{ Apps = $p.AppsUseLightTheme; System = $p.SystemUsesLightTheme }
        Save-State $state $UserStateFile
    }
    $v = [int]($Mode -eq 'Light')
    if (-not (Test-Path $PersonalizeKey)) { New-Item -Path $PersonalizeKey | Out-Null }
    Set-ItemProperty $PersonalizeKey -Name AppsUseLightTheme -Value $v -Type DWord
    Set-ItemProperty $PersonalizeKey -Name SystemUsesLightTheme -Value $v -Type DWord
    Send-ThemeChange
}

# janos appearance light | dark | auto [light-time dark-time] | apply (used by the task) | off (back to before JanOS)
function Set-AppearanceMode {
    param([string]$Mode, [string]$LightAt = '', [string]$DarkAt = '')
    $state = Read-State $UserStateFile
    switch ($Mode.ToLower()) {
        { $_ -in 'light', 'dark' } {
            $m = (Get-Culture).TextInfo.ToTitleCase($_)
            Invoke-Change "use $($m.ToLower()) mode for Windows and apps" {
                Unregister-JanOSTask $TaskNames.Appearance
                Set-WindowsAppearance $m
                $state = Read-State $UserStateFile
                $state.Remove('AppearanceAuto') | Out-Null
                $state['Appearance'] = $m
                Save-State $state $UserStateFile
            }
            return 0
        }
        'auto' {
            if (-not $LightAt) { $LightAt = '07:00' }
            if (-not $DarkAt) { $DarkAt = '19:00' }
            $l = ConvertTo-TimeOfDay $LightAt; $d = ConvertTo-TimeOfDay $DarkAt
            $lt = '{0:hh\:mm}' -f $l; $dt = '{0:hh\:mm}' -f $d
            Invoke-Change "switch to light mode at $lt and dark mode at $dt every day (task `"$($TaskNames.Appearance)`")" {
                $triggers = @((New-ScheduledTaskTrigger -Daily -At $lt), (New-ScheduledTaskTrigger -Daily -At $dt), (New-LogonTrigger))
                Register-JanOSTask $TaskNames.Appearance 'appearance apply' $triggers 'JanOS: light mode by day, dark mode by night, like the macOS Auto appearance.'
                $state['AppearanceAuto'] = [pscustomobject]@{ Light = $lt; Dark = $dt }
                $state['Appearance'] = 'Auto'
                Save-State $state $UserStateFile
                Set-WindowsAppearance (Get-AppearanceForTime (Get-Date).TimeOfDay $l $d)
            }
            return 0
        }
        'apply' {
            $a = $state['AppearanceAuto']
            if (-not $a) { return 0 }
            $want = Get-AppearanceForTime (Get-Date).TimeOfDay (ConvertTo-TimeOfDay $a.Light) (ConvertTo-TimeOfDay $a.Dark)
            if ((Get-WindowsAppearance) -ne $want) { Set-WindowsAppearance $want }
            return 0
        }
        'off' {
            if (-not ($state.ContainsKey('AppearanceBefore') -or (Test-JanOSTask $TaskNames.Appearance))) { return 0 }
            Invoke-Change 'put light/dark mode back as it was before JanOS' {
                Unregister-JanOSTask $TaskNames.Appearance
                $b = $state['AppearanceBefore']
                if ($b) {
                    foreach ($pair in @(@('AppsUseLightTheme', $b.Apps), @('SystemUsesLightTheme', $b.System))) {
                        if ($null -eq $pair[1]) { Remove-ItemProperty $PersonalizeKey -Name $pair[0] -ErrorAction SilentlyContinue }
                        else { Set-ItemProperty $PersonalizeKey -Name $pair[0] -Value ([int]$pair[1]) -Type DWord }
                    }
                    Send-ThemeChange
                }
                foreach ($k in 'AppearanceBefore', 'AppearanceAuto', 'Appearance') { $state.Remove($k) | Out-Null }
                Save-State $state $UserStateFile
            }
            return 0
        }
        default {
            $st = Read-State $UserStateFile
            $current = $(if ($st['Appearance']) { [string]$st['Appearance'] } else { 'Windows default' })
            Write-Host "Use: janos appearance light | dark | auto [07:00 19:00] | off   (now: $current, $((Get-WindowsAppearance).ToLower()))"
            return $(if ($Mode) { 1 } else { 0 })
        }
    }
}

# ---------------------------------------------------------------- the desktop look, by hand or by power source
function Set-DesktopLook {
    param([string]$Look)
    Invoke-Change "use the $Look look (the Mac desktop closes and opens again)" {
        $state = Read-State $UserStateFile
        Save-DesktopBefore $state @($Looks[$Look].Keys)
        Save-State $state $UserStateFile
        Stop-MacDesktop
        Set-DesktopSettings $Looks[$Look]
        Start-MacDesktop
        Write-Log "Look is now $Look." 'Green'
    }
}

function Get-PowerInfo {
    Add-Type -AssemblyName System.Windows.Forms
    $s = [System.Windows.Forms.SystemInformation]::PowerStatus
    [pscustomobject]@{
        HasBattery = -not ([int]$s.BatteryChargeStatus -band 128)      # 128 = no system battery
        OnBattery  = ($s.PowerLineStatus -eq [System.Windows.Forms.PowerLineStatus]::Offline)
    }
}

# Automatic look (janos look auto).
# Fast on battery; plugged in, the look that was in use when "auto" was turned on (Golden Gate or Tahoe).
function Get-LookForPower {
    param([bool]$HasBattery, [bool]$OnBattery, [string]$Plugged = 'Tahoe')
    if ($HasBattery -and $OnBattery) { return 'Fast' }
    if ($Plugged -in 'GoldenGate', 'Tahoe') { return $Plugged }
    return 'Tahoe'
}

# janos look tahoe | fast | auto | apply (used by the task)
function Set-Look {
    param([string]$Requested)
    if (-not (Test-MacDesktop)) { Write-Host 'The look is part of the Mac desktop, which is not installed.' -ForegroundColor Yellow; return 1 }
    $r = $Requested.ToLower()
    if ($r -eq 'apply') {
        $state = Read-State $UserStateFile
        if (-not $state['LookAuto']) { return 0 }
        $p = Get-PowerInfo
        $want = Get-LookForPower $p.HasBattery $p.OnBattery ([string]$state['LookPlugged'])
        if ((Get-JanOSLook) -ne $want -or -not (Test-LookSet)) { Set-DesktopLook $want }
        return 0
    }
    if (-not $r) {
        $state = Read-State $UserStateFile
        Write-Host "Use: janos look goldengate | tahoe | fast | auto   (now: $(Get-JanOSLook)$(if ($state['LookAuto']) { ', automatic' }))"
        return 0
    }
    if ($r -eq 'auto') {
        $p = Get-PowerInfo
        $state = Read-State $UserStateFile
        $plugged = [string]$state['LookPlugged']
        if (-not $state['LookAuto']) { $plugged = Get-JanOSLook }
        if ($plugged -notin 'GoldenGate', 'Tahoe') { $plugged = 'Tahoe' }
        if (-not $p.HasBattery) { Write-Host "This PC has no battery, so the automatic look always stays $plugged." -ForegroundColor Yellow }
        Invoke-Change "use Fast on battery and $plugged when plugged in (task `"$($TaskNames.Look)`")" {
            # Kernel-Power event 105: the power source changed (plugged in or unplugged)
            $cls = Get-CimClass -ClassName MSFT_TaskEventTrigger -Namespace Root/Microsoft/Windows/TaskScheduler
            $power = New-CimInstance -CimClass $cls -ClientOnly
            $power.Subscription = '<QueryList><Query Id="0" Path="System"><Select Path="System">*[System[Provider[@Name=''Microsoft-Windows-Kernel-Power''] and EventID=105]]</Select></Query></QueryList>'
            $power.Enabled = $true
            Register-JanOSTask $TaskNames.Look 'look apply' @((New-LogonTrigger), $power) "JanOS: the Fast look on battery, $plugged when plugged in."
            $state = Read-State $UserStateFile
            $state['LookAuto'] = $true
            $state['LookPlugged'] = $plugged
            Save-State $state $UserStateFile
            $want = Get-LookForPower $p.HasBattery $p.OnBattery $plugged
            if ((Get-JanOSLook) -ne $want -or -not (Test-LookSet)) { Set-DesktopLook $want } else { Write-Log "Look stays $want for now." 'Green' }
        }
        return 0
    }
    $look = ''
    foreach ($k in $Looks.Keys) { if ($k -eq $Requested) { $look = $k } }   # -eq ignores case: tahoe = Tahoe
    if ($Requested -in 'golden-gate', 'golden', 'macos27') { $look = 'GoldenGate' }
    if (-not $look) { Write-Host 'Use: janos look goldengate | tahoe | fast | auto'; return 1 }
    $state = Read-State $UserStateFile
    if ($state['LookAuto'] -and -not $script:DryRunMode) {
        Unregister-JanOSTask $TaskNames.Look
        foreach ($k in 'LookAuto', 'LookPlugged') { $state.Remove($k) | Out-Null }
        Save-State $state $UserStateFile
        Write-Log 'The automatic look is off now.'
    }
    Set-DesktopLook $look
    return 0
}

# ---------------------------------------------------------------- Liquid Glass: from clear to fully tinted (macOS 27)
# janos glass clear | tinted | 0-100 (how tinted)
function Set-Glass {
    param([string]$Value)
    if ((Get-DesktopChoice) -eq 'janos') { return (Set-DockGlass $Value) }
    if (-not (Test-MacDesktop)) { Write-Host 'The glass is part of the Mac desktop, which is not installed.' -ForegroundColor Yellow; return 1 }
    $v = $Value.ToLower()
    $want = $null
    if ($v -eq 'clear') { $want = @{ liquid_estilo = 'nitido'; vidro_tinta = '0.2' } }
    elseif ($v -eq 'tinted') { $want = @{ liquid_estilo = 'tingido'; vidro_tinta = '0.8' } }
    elseif ($v -match '^\d{1,3}$' -and [int]$v -le 100) {
        $style = 'nitido'
        if ([int]$v -ge 50) { $style = 'tingido' }
        $want = @{ liquid_estilo = $style; vidro_tinta = ([double]$v / 100).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) }
    }
    if (-not $want) {
        $now = Get-DesktopSetting 'vidro_tinta'
        if (-not $now) { $now = '0.5' }
        Write-Host "Use: janos glass clear | tinted | 0-100   (now: $(Get-DesktopSetting 'liquid_estilo') $now)"
        return $(if ($v) { 1 } else { 0 })
    }
    Invoke-Change "make the glass $v (the Mac desktop closes and opens again)" {
        $state = Read-State $UserStateFile
        Save-DesktopBefore $state @($want.Keys)
        Save-State $state $UserStateFile
        Stop-MacDesktop
        Set-DesktopSettings $want
        Start-MacDesktop
        Write-Log "Glass is now $v." 'Green'
    }
    return 0
}

# JanOS Desktop: the Dock from clear (0) to tinted (100), at once (no restart)
function Set-DockGlass {
    param([string]$Value)
    $v = $Value.ToLower()
    $n = $null
    if ($v -eq 'clear') { $n = 20 } elseif ($v -eq 'tinted') { $n = 80 } elseif ($v -match '^\d{1,3}$' -and [int]$v -le 100) { $n = [int]$v }
    if ($null -eq $n) {
        $now = Get-JanOSDesktopSetting 'glass'
        if (-not $now) { $now = 'not set (solid)' }
        Write-Host "Use: janos glass clear | tinted | 0-100   (now: $now)"
        return $(if ($v) { 1 } else { 0 })
    }
    Invoke-Change "make the Dock glass $n of 100" {
        Set-JanOSDesktopSetting 'glass' ([string]$n)
        Write-Log "The Dock's glass is now $n of 100." 'Green'
    }
    return 0
}

# ---------------------------------------------------------------- Low Power Mode
# janos battery never | always | battery | adapter | low (JanOS Desktop reads it at once)
function Set-LowPower {
    param([string]$Value)
    $names = [ordered]@{ never = 'never'; always = 'always'; battery = 'only on battery'; adapter = 'only on the power adapter'; low = 'at 20% battery' }
    $v = $Value.ToLower()
    if (-not $names.Contains($v)) {
        $now = Get-JanOSDesktopSetting 'low_power'
        if (-not $now -or -not $names.Contains($now)) { $now = 'battery' }
        Write-Host "Use: janos battery never | always | battery | adapter | low   (now: $($names[$now]))"
        return $(if ($v) { 1 } else { 0 })
    }
    if ((Get-DesktopChoice) -ne 'janos') { Write-Host 'Low Power Mode is part of JanOS Desktop (janos desktop janos). With the Mac desktop, use: janos look auto' -ForegroundColor Yellow; return 1 }
    Invoke-Change "set Low Power Mode to: $($names[$v])" {
        Set-JanOSDesktopSetting 'low_power' $v
        Write-Log "Low Power Mode: $($names[$v])." 'Green'
    }
    return 0
}

# ---------------------------------------------------------------- desktop icon size
# janos icons small | smaller | default
function Set-DesktopIconSize {
    param([string]$Value)
    if (-not (Test-MacDesktop)) { Write-Host 'The desktop icons are drawn by the Mac desktop, which is not installed.' -ForegroundColor Yellow; return 1 }
    $sizes = @{ small = '48'; smaller = '40'; default = $null }
    $v = $Value.ToLower()
    if (-not $sizes.ContainsKey($v)) {
        $now = Get-DesktopSetting 'mesa_icone_tamanho'
        $name = $(if ($now -eq '48') { 'small' } elseif ($now -eq '40') { 'smaller' } elseif ($now) { "$now px" } else { 'default' })
        Write-Host "Use: janos icons small | smaller | default   (now: $name)"
        return $(if ($v) { 1 } else { 0 })
    }
    Invoke-Change "make the desktop icons $v (the Mac desktop closes and opens again)" {
        $state = Read-State $UserStateFile
        Save-DesktopBefore $state @('mesa_icone_tamanho')
        Save-State $state $UserStateFile
        Stop-MacDesktop
        Set-DesktopSettings @{ mesa_icone_tamanho = $sizes[$v] }
        Start-MacDesktop
        Write-Log "Desktop icons: $v." 'Green'
    }
    return 0
}

# ---------------------------------------------------------------- Mac keyboard shortcuts (PowerToys Keyboard Manager)
function Merge-KeyRemaps {
    param([object[]]$Existing, [object[]]$Wanted)
    $list = New-Object System.Collections.ArrayList
    foreach ($e in @($Existing)) { if ($e) { [void]$list.Add($e) } }
    $added = @()
    foreach ($w in $Wanted) {
        # a shortcut the user already remapped is left as the user made it
        if (-not (@($list) | Where-Object { $_.originalKeys -eq $w.From })) {
            [void]$list.Add([pscustomobject]@{ originalKeys = $w.From; newRemapKeys = $w.To })
            $added += $w.From
        }
    }
    return [pscustomobject]@{ List = @($list); Added = $added }
}

# Takes out only the remaps JanOS added, and only while they still do what JanOS set.
function Remove-KeyRemaps {
    param([object[]]$Existing, [string[]]$Added, [object[]]$Wanted)
    $ours = @{}
    foreach ($w in $Wanted) { $ours[$w.From] = $w.To }
    return @(@($Existing) | Where-Object { $_ -and -not ($Added -contains $_.originalKeys -and $ours[$_.originalKeys] -eq $_.newRemapKeys) })
}

function Find-PowerToys {
    $p = Get-Process PowerToys -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($p -and $p.Path) { return $p.Path }
    foreach ($c in (Join-Path $env:LOCALAPPDATA 'PowerToys\PowerToys.exe'), (Join-Path $env:ProgramFiles 'PowerToys\PowerToys.exe')) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

function Stop-PowerToys {
    $was = [bool](Get-Process PowerToys -ErrorAction SilentlyContinue)
    Get-Process PowerToys, PowerToys.KeyboardManagerEngine -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($was) { Start-Sleep -Seconds 2 }
    return $was
}

function Write-JsonFile {
    param([string]$Path, $Object)
    New-Item -ItemType Directory -Force (Split-Path -Parent $Path) | Out-Null
    [IO.File]::WriteAllText($Path, ($Object | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding($false)))
}

function Read-KbmConfig {
    if (Test-Path -LiteralPath $KbmConfigFile) { return (Get-Content -LiteralPath $KbmConfigFile -Raw -Encoding UTF8 | ConvertFrom-Json) }
    return [pscustomobject]@{
        remapKeys            = [pscustomobject]@{ inProcess = @() }
        remapKeysToText      = [pscustomobject]@{ inProcess = @() }
        remapShortcuts       = [pscustomobject]@{ global = @(); appSpecific = @() }
        remapShortcutsToText = [pscustomobject]@{ global = @(); appSpecific = @() }
    }
}

# janos keys mac | off
function Set-MacKeys {
    param([bool]$On)
    $state = Read-State $UserStateFile
    if (-not $On) {
        if (-not $state['MacKeys']) { Write-Host 'The Mac shortcuts are not on.'; return 0 }
        Invoke-Change 'take out the Mac shortcuts JanOS added to PowerToys' {
            $was = Stop-PowerToys
            $cfg = Read-KbmConfig
            $cfg.remapShortcuts.global = @(Remove-KeyRemaps @($cfg.remapShortcuts.global) @($state['KeysAdded']) $MacShortcuts)
            Write-JsonFile $KbmConfigFile $cfg
            if ($state.ContainsKey('KbmEnabledBefore') -and $state['KbmEnabledBefore'] -eq $false -and (Test-Path -LiteralPath $PowerToysSettingsFile)) {
                $s = Get-Content -LiteralPath $PowerToysSettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
                $s.enabled.'Keyboard Manager' = $false
                Write-JsonFile $PowerToysSettingsFile $s
            }
            foreach ($k in 'MacKeys', 'KeysAdded', 'KbmEnabledBefore') { $state.Remove($k) | Out-Null }
            Save-State $state $UserStateFile
            $exe = Find-PowerToys
            if ($was -and $exe) { Start-Process -FilePath $exe }
        }
        return 0
    }
    $exe = Find-PowerToys
    if (-not $exe) {
        Write-Host 'The Mac shortcuts use PowerToys Keyboard Manager. PowerToys is a free Microsoft app (MIT License).'
        if (-not (Get-Command winget -ErrorAction SilentlyContinue)) { Write-Log 'Install PowerToys from https://aka.ms/installpowertoys, then run: janos keys mac' 'Yellow'; return 1 }
        if ($script:DryRunMode) { Write-Log '  [dry run] would install PowerToys with winget' 'DarkGray' }
        else {
            if (-not (Confirm-Choice 'Install PowerToys now (winget, from Microsoft)?' $true)) { return 1 }
            & winget install --id Microsoft.PowerToys --exact --source winget --scope user
            $exe = Find-PowerToys
            if (-not $exe) { Write-Log 'PowerToys was not installed. Nothing was changed.' 'Red'; return 1 }
            $state['PowerToysInstalledByJanOS'] = $true
            Save-State $state $UserStateFile
        }
    }
    Write-Host 'Mac shortcuts (Alt is where Command is on a Mac keyboard):'
    Write-Host ('  ' + (($MacShortcuts | ForEach-Object { $_.Text }) -join ', '))
    Invoke-Change 'add them to PowerToys Keyboard Manager (your own remaps stay) and restart PowerToys' {
        $was = Stop-PowerToys
        $cfg = Read-KbmConfig
        if (-not $cfg.remapShortcuts) { $cfg | Add-Member -NotePropertyName remapShortcuts -NotePropertyValue ([pscustomobject]@{ global = @(); appSpecific = @() }) }
        $r = Merge-KeyRemaps @($cfg.remapShortcuts.global) $MacShortcuts
        $cfg.remapShortcuts.global = @($r.List)
        Write-JsonFile $KbmConfigFile $cfg
        if (Test-Path -LiteralPath $PowerToysSettingsFile) {
            $s = Get-Content -LiteralPath $PowerToysSettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($s.enabled) {
                $before = [bool]$s.enabled.'Keyboard Manager'
                if (-not $state.ContainsKey('KbmEnabledBefore')) { $state['KbmEnabledBefore'] = $before }
                if (-not $before) {
                    if ($s.enabled.PSObject.Properties['Keyboard Manager']) { $s.enabled.'Keyboard Manager' = $true }
                    else { $s.enabled | Add-Member -NotePropertyName 'Keyboard Manager' -NotePropertyValue $true }
                    Write-JsonFile $PowerToysSettingsFile $s
                }
            }
        }
        $state['KeysAdded'] = @(@($state['KeysAdded']) + @($r.Added) | Where-Object { $_ } | Select-Object -Unique)
        $state['MacKeys'] = $true
        Save-State $state $UserStateFile
        Start-Process -FilePath $exe
        Write-Log ("  {0} shortcuts added, {1} were already there." -f @($r.Added).Count, ($MacShortcuts.Count - @($r.Added).Count)) 'Green'
        if (-not $was) { Write-Log '  PowerToys started; it starts with Windows from now on if its own setting says so.' }
    }
    return 0
}

function Test-MacKeysInPlace {
    if (-not (Find-PowerToys)) { return $false }
    $cfg = Read-KbmConfig
    $have = @(@($cfg.remapShortcuts.global) | ForEach-Object { $_.originalKeys })
    foreach ($w in $MacShortcuts) { if ($have -notcontains $w.From) { return $false } }
    return $true
}

# ---------------------------------------------------------------- startup sound (the user's own .wav)
function Test-WavFile {
    param([string]$Path)
    $b = New-Object byte[] 12
    $fs = [IO.File]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    try { $n = $fs.Read($b, 0, 12) } finally { $fs.Dispose() }
    return ($n -eq 12 -and [Text.Encoding]::ASCII.GetString($b, 0, 4) -eq 'RIFF' -and [Text.Encoding]::ASCII.GetString($b, 8, 4) -eq 'WAVE')
}

# janos sound <file.wav> | off | play
function Set-StartupSound {
    param([string]$Source)
    $state = Read-State $UserStateFile
    if ($Source -eq 'play') {
        if (-not (Test-Path -LiteralPath $SoundFile)) { Write-Host 'No startup sound is set. Set one: janos sound "C:\path\to\sound.wav"'; return 0 }
        (New-Object Media.SoundPlayer $SoundFile).PlaySync()
        return 0
    }
    if ($Source -eq 'off') {
        Invoke-Change 'stop the startup sound' {
            Unregister-JanOSTask $TaskNames.Sound
            Remove-Item -LiteralPath $SoundFile -Force -ErrorAction SilentlyContinue
            $state.Remove('StartupSound') | Out-Null
            Save-State $state $UserStateFile
        }
        return 0
    }
    if (-not $Source -or -not (Test-Path -LiteralPath $Source -PathType Leaf)) { Write-Host 'Use: janos sound "C:\path\to\sound.wav"   or   janos sound off   (test it: janos sound play)'; return 1 }
    if (-not (Test-WavFile $Source)) { Write-Log 'That file is not a .wav sound. Save it as WAV first (for example with the free Audacity).' 'Red'; return 1 }
    Invoke-Change "play $([IO.Path]::GetFileName($Source)) when you sign in (task `"$($TaskNames.Sound)`")" {
        New-Item -ItemType Directory -Force $UserDir | Out-Null
        if ((Resolve-Path -LiteralPath $Source).Path -ne $SoundFile) { Copy-Item -LiteralPath $Source -Destination $SoundFile -Force }
        Register-JanOSTask $TaskNames.Sound 'sound play' @(New-LogonTrigger) 'JanOS: plays your startup sound when you sign in.'
        $state['StartupSound'] = $true
        Save-State $state $UserStateFile
        Write-Log '  Test it now: janos sound play' 'Green'
    }
    return 0
}

# ---------------------------------------------------------------- Start menu shortcuts
function New-JanOSShortcuts {
    New-Item -ItemType Directory -Force $StartMenuDir | Out-Null
    $sh = New-Object -ComObject WScript.Shell
    $cmd = "$env:SystemRoot\System32\cmd.exe"
    $janos = Join-Path $AppDir 'janos.cmd'
    # /k keeps the window open to read; /c closes it when done
    foreach ($s in @(@('JanOS status', 'status', '/k'), @('JanOS doctor', 'doctor', '/k'), @('Restart JanOS', 'restart', '/c'), @('JanOS Update', 'update', '/k'))) {
        $l = $sh.CreateShortcut((Join-Path $StartMenuDir "$($s[0]).lnk"))
        $l.TargetPath = $cmd; $l.Arguments = ('{2} "{0}" {1}' -f $janos, $s[1], $s[2]); $l.WorkingDirectory = $AppDir; $l.Save()
    }
    $l = $sh.CreateShortcut((Join-Path $StartMenuDir 'Uninstall JanOS.lnk'))
    $l.TargetPath = Join-Path $AppDir 'uninstall.cmd'; $l.WorkingDirectory = $AppDir; $l.Save()
}

# janos restart (and the Restart JanOS shortcut): closes the Mac desktop and opens it again as this account, to clear
# a stuck menu or a slow desktop. One started with administrator rights can only be closed with them: Windows asks once.
function Restart-MacDesktop {
    if ((Get-DesktopChoice) -eq 'janos') { return (Restart-JanOSDesktop) }
    if (-not (Test-MacDesktop)) { Write-Host 'The Mac desktop is not installed.' -ForegroundColor Yellow; return 1 }
    Write-Log 'Restarting the Mac desktop...'
    Stop-MacDesktop
    if (Test-MacDesktopRunning) {
        Write-Log '  it runs with administrator rights: click Yes in the Windows prompt to close it' 'Yellow'
        Start-Process powershell -Verb RunAs -WindowStyle Hidden -Wait -ArgumentList ('-NoProfile -Command "Stop-Process -Name {0} -Force -ErrorAction SilentlyContinue"' -f $DesktopProcess)
        Start-Sleep -Milliseconds 700
    }
    Start-MacDesktop
    if (Test-MacDesktopRunning) { Write-Log 'Mac desktop restarted.' 'Green'; return 0 }
    Write-Log 'The Mac desktop did not start again. Sign out and in, or run: janos doctor' 'Red'
    return 1
}

# The sign-in task the Mac desktop's own installer makes: the same name and settings, so its own uninstaller removes it
# too. An install of the desktop that was stopped part way leaves it out, and then the desktop does not start after a
# restart of the PC.
function Register-MacDesktopTask {
    $user = Get-CurrentUserId
    $action = New-ScheduledTaskAction -Execute $DesktopExe -WorkingDirectory (Split-Path -Parent $DesktopExe)
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 4 -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $DesktopTask -Action $action -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $user) -Principal $principal -Settings $settings -Description 'Starts the Mac desktop at sign-in (made by JanOS the way its own installer makes it)' -Force | Out-Null
}

# ---------------------------------------------------------------- JanOS Desktop: JanOS's own menu bar and Dock
# Built from src\JanOSDesktop.cs, so every JanOS update (from JanOS's own GitHub) updates it too. The task
# "JanOS Desktop" starts it at sign-in as this account, with normal rights. It quits when the event
# Local\JanOSDesktopQuit is set, and gives the Windows taskbar back; JanOSDesktop.exe -restore does that last part
# when it was stopped another way.
function Stop-JanOSDesktop {
    if (-not (Test-JanOSDesktopRunning)) { return }
    try {
        $quit = [Threading.EventWaitHandle]::OpenExisting('Local\JanOSDesktopQuit')
        [void]$quit.Set()
        $quit.Dispose()
    } catch { Write-Verbose "JanOS Desktop has no quit event: $($_.Exception.Message)" }
    for ($i = 0; $i -lt 20 -and (Test-JanOSDesktopRunning); $i++) { Start-Sleep -Milliseconds 250 }
    if (Test-JanOSDesktopRunning) {
        Get-Process $JanOSDesktopProcess -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300
        if (Test-Path -LiteralPath $JanOSDesktopExe) { Start-Process -FilePath $JanOSDesktopExe -ArgumentList '-restore' -Wait }
    }
}

# Never as administrator, like the Mac desktop: the task (normal rights) or Explorer starts it as the account.
function Start-JanOSDesktop {
    if ((Test-JanOSDesktopRunning) -or -not (Test-Path -LiteralPath $JanOSDesktopExe)) { return }
    if (Get-ScheduledTask -TaskName $JanOSDesktopTask -ErrorAction SilentlyContinue) { Start-ScheduledTask -TaskName $JanOSDesktopTask }
    elseif (Test-Admin) { Start-Process -FilePath (Join-Path $env:WINDIR 'explorer.exe') -ArgumentList ('"{0}"' -f $JanOSDesktopExe) }
    else { Start-Process -FilePath $JanOSDesktopExe }
    for ($i = 0; $i -lt 20 -and -not (Test-JanOSDesktopRunning); $i++) { Start-Sleep -Milliseconds 250 }
}

function Restart-JanOSDesktop {
    Write-Log 'Restarting JanOS Desktop...'
    if ($script:DryRunMode) { Write-Log '  [dry run] would build JanOS Desktop again if its source changed, close it and open it again' 'DarkGray'; return 0 }
    if (-not (Install-JanOSDesktop)) { return 1 }
    Stop-JanOSDesktop
    Start-JanOSDesktop
    if (Test-JanOSDesktopRunning) { Write-Log 'JanOS Desktop restarted.' 'Green'; return 0 }
    Write-Log 'JanOS Desktop did not start again. Run: janos doctor' 'Red'
    return 1
}

# The Windows parts JanOS Desktop's Now Playing and Share are built against (Windows' media controls and share sheet, Windows 10 1809 and newer).
function Get-JanOSDesktopReferenceList {
    $csc = Get-CSharpCompiler
    if (-not $csc) { return @() }
    $fw = Split-Path $csc
    $wm = Join-Path $env:WINDIR 'System32\WinMetadata'
    $refs = @((Join-Path $fw 'System.Runtime.dll'), (Join-Path $fw 'System.Runtime.InteropServices.WindowsRuntime.dll'), (Join-Path $wm 'Windows.Foundation.winmd'), (Join-Path $wm 'Windows.Media.winmd'), (Join-Path $wm 'Windows.Devices.winmd'), (Join-Path $wm 'Windows.ApplicationModel.winmd'), (Join-Path $wm 'Windows.Storage.winmd'), (Join-Path $wm 'Windows.Graphics.winmd'), (Join-Path $wm 'Windows.AI.winmd'))
    if (@($refs | Where-Object { -not (Test-Path -LiteralPath $_) }).Count) { return @() }
    return $refs
}

# Builds JanOSDesktop.exe from this JanOS (again only when its source changed) and makes its sign-in task.
# Without Windows' media controls it is built without Now Playing. Returns $true when both are ready.
function Install-JanOSDesktop {
    if ($script:DryRunMode) { Write-Log '  [dry run] would build JanOS Desktop from src\JanOSDesktop.cs and start it at sign-in' 'DarkGray'; return $true }
    $refs = @(Get-JanOSDesktopReferenceList)
    $built = $false
    if ($refs.Count) { $built = Build-JanOSProgram 'JanOSDesktop' -References $refs -BeforeReplace { Stop-JanOSDesktop } }
    if (-not $built) {
        $built = Build-JanOSProgram 'JanOSDesktop' -Define 'NOMEDIA' -BeforeReplace { Stop-JanOSDesktop }
        if ($built) { Write-Log '  JanOS Desktop was built without Now Playing: this Windows has no media controls for apps' 'Yellow' }
    }
    if (-not $built) {
        Write-Log 'JanOS Desktop could not be built: it needs the C# compiler of .NET Framework 4, which is part of Windows (details in the log).' 'Red'
        return $false
    }
    $action = New-ScheduledTaskAction -Execute $JanOSDesktopExe
    $principal = New-ScheduledTaskPrincipal -UserId (Get-CurrentUserId) -LogonType Interactive -RunLevel Limited
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 4 -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $JanOSDesktopTask -Action $action -Trigger (New-LogonTrigger) -Principal $principal -Settings $settings -Description 'JanOS Desktop: the menu bar and Dock of JanOS (janos desktop mac turns it off)' -Force | Out-Null
    return $true
}

# With JanOS Desktop the Mac desktop's sign-in task is turned off (MacTaskOff notes it, to turn it on again later).
function Disable-MacDesktopTask {
    $mac = Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue
    if (-not $mac -or $mac.State -eq 'Disabled') { return }
    try {
        Disable-ScheduledTask -TaskName $DesktopTask -ErrorAction Stop | Out-Null
        $s = Read-State $UserStateFile
        $s['MacTaskOff'] = $true
        Save-State $s $UserStateFile
    } catch { Write-Log "  the Mac desktop's sign-in task could not be turned off ($($_.Exception.Message)): it may start beside JanOS Desktop at sign-in" 'Yellow' }
}

# janos desktop [janos|mac|remove]: which desktop runs.
#   janos = JanOS Desktop, JanOS's own menu bar and Dock (comes and updates with JanOS)
#   mac   = the Mac desktop (WacOS by renzyxx, installed separately)
# The other one stays installed, so switching back is one command.
function Set-DesktopChoice {
    param([string]$Choice)
    $now = Get-DesktopChoice
    if (-not $Choice) {
        if ($now -eq 'janos') { Write-Row 'Desktop' "JanOS Desktop, $(if (Test-JanOSDesktopRunning) { 'running' } else { 'not running (janos doctor)' })" (Test-JanOSDesktopRunning) }
        else { Write-Row 'Desktop' "the Mac desktop, $(if (-not (Test-MacDesktop)) { 'not installed' } elseif (Test-MacDesktopRunning) { 'running' } else { 'not running' })" $null }
        Write-Host '  Change it: janos desktop janos  (JanOS''s own menu bar and Dock)   or   janos desktop mac'
        return 0
    }
    $state = Read-State $UserStateFile
    switch ($Choice.ToLower()) {
        'janos' {
            Write-Log 'Building JanOS Desktop from this JanOS...'
            if (-not (Install-JanOSDesktop)) { return 1 }
            Invoke-Change 'use JanOS Desktop: the Mac desktop closes and stays installed (janos desktop mac brings it back)' {
                $state['DesktopChoice'] = 'janos'
                Save-State $state $UserStateFile
                Stop-MacDesktop
                Disable-MacDesktopTask
                # the Mac desktop draws its own desktop icons, so JanOS hid the Windows ones: JanOS Desktop shows them
                if ((Get-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue).HideIcons -eq 1) {
                    Start-Process -FilePath $JanOSDesktopExe -ArgumentList '-icons', 'show' -Wait
                    $s = Read-State $UserStateFile
                    $s['DesktopIconsShown'] = $true
                    Save-State $s $UserStateFile
                }
                Start-JanOSDesktop
            }
            if ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green'; return 0 }
            if (Test-JanOSDesktopRunning) { Write-Log 'JanOS Desktop is on: the menu bar at the top and the Dock at the bottom. janos desktop mac switches back.' 'Green'; return 0 }
            Write-Log 'JanOS Desktop did not start. Run: janos doctor' 'Red'
            return 1
        }
        { $_ -in 'mac', 'wacos' } {
            Invoke-Change 'use the Mac desktop again (JanOS Desktop closes and gives the Windows taskbar back)' {
                Stop-JanOSDesktop
                Unregister-ScheduledTask -TaskName $JanOSDesktopTask -Confirm:$false -ErrorAction SilentlyContinue
                $off = $state['MacTaskOff']
                if ($state['DesktopIconsShown'] -and (Test-MacDesktop) -and (Test-Path -LiteralPath $JanOSDesktopExe)) { Start-Process -FilePath $JanOSDesktopExe -ArgumentList '-icons', 'hide' -Wait }
                foreach ($k in 'DesktopChoice', 'MacTaskOff', 'DesktopIconsShown') { $state.Remove($k) | Out-Null }
                Save-State $state $UserStateFile
                if (Test-MacDesktop) {
                    if ($off) { Enable-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue | Out-Null }
                    if (-not (Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue)) { Register-MacDesktopTask }
                    Start-MacDesktop
                }
            }
            if ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green'; return 0 }
            if (-not (Test-MacDesktop)) { Write-Log 'JanOS Desktop is off and the Windows taskbar is back. The Mac desktop is not installed (install.cmd installs it).' 'Yellow'; return 0 }
            if (Test-MacDesktopRunning) { Write-Log 'The Mac desktop is back. janos desktop janos switches to JanOS Desktop.' 'Green'; return 0 }
            Write-Log 'The Mac desktop did not start. Run: janos doctor' 'Red'
            return 1
        }
        'remove' { return (Remove-MacDesktop) }
        default { Write-Host 'Use: janos desktop janos|mac|remove' -ForegroundColor Yellow; return 1 }
    }
}

# janos screenshot windows|mac: which tool takes screenshots. windows = the Windows Snipping Tool alone, the lightest:
# the desktop's own Mac screenshot tool stops running in the background (captura_mac=0). mac = the desktop's tool again.
function Set-ScreenshotTool {
    param([string]$Tool)
    if (-not (Test-MacDesktop)) { Write-Host 'The Mac screenshot tool is part of the Mac desktop, which is not installed.' -ForegroundColor Yellow; return 1 }
    $now = if ((Get-DesktopSetting 'captura_mac') -eq '0') { 'windows' } else { 'mac' }
    switch ($Tool.ToLower()) {
        'windows' { $value = '0'; $what = 'take screenshots with the Windows Snipping Tool only (the Mac screenshot tool stops running)' }
        'mac' { $value = $null; $what = 'take screenshots with the Mac desktop''s screenshot tool again' }
        default { Write-Host "Use: janos screenshot windows | mac   (now: $now; windows is lighter on a slow PC)"; return [int]($Tool -ne '') }
    }
    Invoke-Change "$what (the Mac desktop closes and opens again)" {
        $state = Read-State $UserStateFile
        Save-DesktopBefore $state @('captura_mac')
        Save-State $state $UserStateFile
        Stop-MacDesktop
        Set-DesktopSettings @{ captura_mac = $value }
        Start-MacDesktop
        Write-Log "Screenshots: $($Tool.ToLower())." 'Green'
    }
    return 0
}

function Add-JanOSToPath {
    $path = [Environment]::GetEnvironmentVariable('Path', 'User')
    $parts = @(([string]$path) -split ';' | Where-Object { $_ })
    if ($parts -contains $AppDir) { return $false }
    [Environment]::SetEnvironmentVariable('Path', (@($parts) + $AppDir) -join ';', 'User')
    return $true
}

# ---------------------------------------------------------------- export and import of the choices
function Export-JanOSSettings {
    param([string]$Path)
    if (-not $Path) { $Path = Join-Path ([Environment]::GetFolderPath('Desktop')) 'JanOS-settings.zip' }
    if ($Path -notlike '*.zip') { $Path += '.zip' }
    $state = Read-State $UserStateFile
    $look = $null; $glass = $null; $icons = $null
    if (Test-MacDesktop) {
        $look = Get-JanOSLook
        $glass = [ordered]@{ liquid_estilo = (Get-DesktopSetting 'liquid_estilo'); vidro_tinta = (Get-DesktopSetting 'vidro_tinta') }
        $icons = Get-DesktopSetting 'mesa_icone_tamanho'
    }
    $folders = Get-FolderProtection
    $settings = [ordered]@{
        JanOS          = $JanOSVersion
        Look           = $look
        LookAuto       = [bool]$state['LookAuto']
        LookPlugged    = $state['LookPlugged']
        Glass          = $glass
        IconSize       = $icons
        Protect        = [bool]$state['Protect']
        PrivateFolders = [bool]($folders -and $folders.On)
        Optimize       = [bool]$state['Optimize']
        Watches        = @($state['Watches'] | Where-Object { $_ } | ForEach-Object { [ordered]@{ Url = $_.Url; Find = $_.Find } })
        Appearance     = $state['Appearance']
        AppearanceAuto = $state['AppearanceAuto']
        MacKeys        = [bool]$state['MacKeys']
        UpdateNotice   = [bool]$state['UpdateNotice']
        Skips          = @($state['Skips'] | Where-Object { $_ })
    }
    Invoke-Change "save your JanOS settings to $Path" {
        $tmp = Join-Path $env:TEMP ('janos-export-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        New-Item -ItemType Directory -Force $tmp | Out-Null
        try {
            Write-JsonFile (Join-Path $tmp 'settings.json') $settings
            if (Test-Path -LiteralPath $SavedLogo) { Copy-Item -LiteralPath $SavedLogo -Destination (Join-Path $tmp 'boot-logo.bmp') }
            if (Test-Path -LiteralPath $SoundFile) { Copy-Item -LiteralPath $SoundFile -Destination (Join-Path $tmp 'startup-sound.wav') }
            Compress-Archive -Path (Join-Path $tmp '*') -DestinationPath $Path -Force
        } finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
        Write-Log "JanOS settings saved to $Path" 'Green'
        Write-Host '  On another PC (after install.cmd): janos import "<that file>"'
    }
    return 0
}

function Import-JanOSSettings {
    param([string]$Path)
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { Write-Host 'Use: janos import "C:\path\to\JanOS-settings.zip"'; return 1 }
    $tmp = Join-Path $env:TEMP ('janos-import-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    try {
        Expand-Archive -LiteralPath $Path -DestinationPath $tmp -Force
        $file = Join-Path $tmp 'settings.json'
        if (-not (Test-Path -LiteralPath $file)) { Write-Log 'That zip is not a JanOS settings file (no settings.json).' 'Red'; return 1 }
        $s = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json
        if (-not $s.JanOS) { Write-Log 'That zip is not a JanOS settings file.' 'Red'; return 1 }
        $logo = Join-Path $tmp 'boot-logo.bmp'; $hasLogo = Test-Path -LiteralPath $logo
        $wav = Join-Path $tmp 'startup-sound.wav'; $hasWav = Test-Path -LiteralPath $wav
        $desktop = Test-MacDesktop
        Write-Host "JanOS settings from JanOS $($s.JanOS):" -ForegroundColor White
        if ($desktop -and $s.LookAuto) { Write-Host "  - automatic look (Fast on battery, $(if ($s.LookPlugged) { $s.LookPlugged } else { 'Tahoe' }) plugged in)" }
        elseif ($desktop -and $s.Look) { Write-Host "  - the $($s.Look) look" }
        if ($s.AppearanceAuto) { Write-Host "  - light mode at $($s.AppearanceAuto.Light), dark mode at $($s.AppearanceAuto.Dark)" }
        elseif ($s.Appearance) { Write-Host "  - $(([string]$s.Appearance).ToLower()) mode" }
        if ($s.MacKeys) { Write-Host '  - Mac keyboard shortcuts (PowerToys)' }
        if ($hasWav) { Write-Host '  - the startup sound' }
        if ($s.UpdateNotice) { Write-Host '  - update notice' }
        if ($desktop -and $s.Glass -and $s.Glass.vidro_tinta) { Write-Host "  - glass $($s.Glass.liquid_estilo) $($s.Glass.vidro_tinta)" }
        if ($desktop -and $s.IconSize) { Write-Host "  - desktop icons size $($s.IconSize)" }
        if ($s.Protect) { Write-Host '  - JanOS Protect' }
        if ($s.PrivateFolders) { Write-Host '  - private folders (asks for administrator rights)' }
        if ($s.Optimize) { Write-Host '  - janos optimize' }
        if (@($s.Watches).Count) { Write-Host "  - $(@($s.Watches).Count) watched page(s)" }
        if ($hasLogo) { Write-Host '  - the boot picture (asks for administrator rights)' }
        if (@($s.Skips).Count) { Write-Host "  - parts left out at the next install or update: $(@($s.Skips) -join ', ')" }
        if (-not (Confirm-Choice 'Use these settings here?' $true)) { Write-Log 'Cancelled, nothing changed.'; return 0 }
        $state = Read-State $UserStateFile
        if (@($s.Skips).Count) { $state['Skips'] = @($s.Skips); Save-State $state $UserStateFile }
        if ($desktop -and $s.Look -and $Looks.ContainsKey([string]$s.Look)) { Invoke-Step 'Look' { [void](Set-Look ([string]$s.Look)) } }
        if ($desktop -and $s.LookAuto) {
            if ($s.LookPlugged -and -not $script:DryRunMode) { $st = Read-State $UserStateFile; $st['LookPlugged'] = [string]$s.LookPlugged; Save-State $st $UserStateFile }
            Invoke-Step 'Automatic look' { [void](Set-Look 'auto') }
        }
        if ($desktop -and (($s.Glass -and $s.Glass.vidro_tinta) -or $s.IconSize)) {
            Invoke-Step 'Glass and icons' {
                $want = @{}
                if ($s.Glass -and $s.Glass.vidro_tinta) { $want['liquid_estilo'] = [string]$s.Glass.liquid_estilo; $want['vidro_tinta'] = [string]$s.Glass.vidro_tinta }
                if ($s.IconSize) { $want['mesa_icone_tamanho'] = [string]$s.IconSize }
                Invoke-Change 'set the glass and the desktop icon size (the Mac desktop closes and opens again)' {
                    $st = Read-State $UserStateFile; Save-DesktopBefore $st @($want.Keys); Save-State $st $UserStateFile
                    Stop-MacDesktop; Set-DesktopSettings $want; Start-MacDesktop
                }
            }
        }
        if ($s.Protect) { Invoke-Step 'JanOS Protect' { [void](Set-Protect $true) } }
        if ($s.Optimize) { Invoke-Step 'Optimize' { [void](Set-Optimize 'on') } }
        foreach ($w in @($s.Watches | Where-Object { $_ -and $_.Url })) { Invoke-Step "Watch $($w.Url)" { [void](Invoke-PageWatch 'add' ([string]$w.Url) ([string]$w.Find)) } }
        if ($s.PrivateFolders) { Invoke-Step 'Private folders' { if (Set-FolderProtection 'on') { throw 'not turned on' } } }
        if ($s.AppearanceAuto) { Invoke-Step 'Appearance' { [void](Set-AppearanceMode 'auto' $s.AppearanceAuto.Light $s.AppearanceAuto.Dark) } }
        elseif ($s.Appearance -in 'Light', 'Dark') { Invoke-Step 'Appearance' { [void](Set-AppearanceMode ([string]$s.Appearance)) } }
        if ($s.MacKeys) { Invoke-Step 'Mac shortcuts' { if (Set-MacKeys $true) { throw 'not added' } } }
        if ($hasWav) { Invoke-Step 'Startup sound' { if (Set-StartupSound $wav) { throw 'not set' } } }
        if ($s.UpdateNotice) { Invoke-Step 'Update notice' { Set-UpdateNotice $true } }
        if ($hasLogo) { Invoke-Step 'Boot logo' { if (Set-JanOSBootLogo $logo -Inner) { throw 'not changed' } } }
        if ($script:Failures) { Write-Log 'Some settings could not be used (see above).' 'Yellow'; return 1 }
        if ($script:DryRunMode) { Write-Log 'Dry run finished. Nothing was changed.' 'Green' } else { Write-Log 'JanOS settings imported.' 'Green' }
        return 0
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

# ---------------------------------------------------------------- doctor: find what broke and put it right
function Get-GuardLastLine { Get-Content -LiteralPath (Join-Path $MachineDir 'guard.log') -Tail 1 -ErrorAction SilentlyContinue }

function Invoke-Doctor {
    $state = Read-State $UserStateFile
    $m = Read-State $MachineStateFile
    if (-not $state.Count -and -not $m.Count) { Write-Host '  JanOS is not installed. Run install.cmd.' -ForegroundColor Yellow; return 1 }
    $problems = New-Object System.Collections.ArrayList
    $checked = 0
    $add = { param($Text, $Fix, $Admin) [void]$problems.Add([pscustomobject]@{ Text = $Text; Fix = $Fix; Admin = @($Admin | Where-Object { $_ }) }) }

    # JanOS Desktop, when it is the desktop
    $janosDesk = (Get-DesktopChoice) -eq 'janos'
    if ($janosDesk) {
        $checked++
        if (-not (Test-Path -LiteralPath $JanOSDesktopExe) -or -not (Get-ScheduledTask -TaskName $JanOSDesktopTask -ErrorAction SilentlyContinue)) {
            & $add 'JanOS Desktop is missing its program or its sign-in task.' { if (Install-JanOSDesktop) { Start-JanOSDesktop } } $null
        } elseif (-not (Test-JanOSDesktopRunning)) { & $add 'JanOS Desktop is not running.' { Start-JanOSDesktop } $null }
        $checked++
        if (Test-MacDesktopRunning) { & $add 'The Mac desktop runs beside JanOS Desktop.' { Stop-MacDesktop } $null }
    }
    # the Mac desktop
    if ($state.ContainsKey('DesktopSettingsBefore')) {
        $checked++
        if (-not (Test-MacDesktop)) { if (-not $janosDesk) { & $add 'The Mac desktop is not installed any more. Run install.cmd to get it back.' $null $null } }
        else {
            if (-not $janosDesk -and -not (Test-MacDesktopRunning)) { & $add 'The Mac desktop is not running.' { Start-MacDesktop } $null }
            $checked++
            if (-not $janosDesk -and -not (Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue)) {
                & $add 'The Mac desktop has no sign-in task, so it does not start after a restart (its install was stopped part way).' { Register-MacDesktopTask } $null
            }
            $checked++
            if (-not (Test-LookSet)) {
                $fit = Get-DefaultLook
                & $add "No look is set (a reinstall of the Mac desktop resets it), so the desktop runs its own heavier default." ([scriptblock]::Create("Set-DesktopLook '$fit'")) $null
            }
            if (@($DesktopUpdateOff.Keys | Where-Object { (Get-DesktopSetting $_) -ne $DesktopUpdateOff[$_] }).Count) {
                & $add 'The Mac desktop checks for its own updates again (JanOS installs them: janos update).' { Stop-MacDesktop; Set-DesktopSettings $DesktopUpdateOff; Start-MacDesktop } $null
            }
            if ((Get-DesktopSetting 'barra_bateria_estilo') -ne 'separado' -or (Get-DesktopSetting 'ocultar_windows') -ne '1') {
                & $add 'The battery % or the hidden Windows taskbar setting was changed.' { Stop-MacDesktop; Set-DesktopSettings @{ barra_bateria_estilo = 'separado'; ocultar_windows = '1' }; Start-MacDesktop } $null
            }
        }
    }
    if ($state['Icons'] -and (Test-MacDesktop)) {
        $checked++
        if (-not (Test-MacIconsOn)) {
            & $add 'The Mac icons were replaced by the Windows ones.' { [void](Clear-OrphanMacIcon); Invoke-DesktopIconTool 'icones-sistema.ps1' } $null
        }
    }
    # the janos command and shortcuts
    if (Test-Path -LiteralPath $AppDir) {
        $checked++
        if (@(([string][Environment]::GetEnvironmentVariable('Path', 'User')) -split ';') -notcontains $AppDir) { & $add 'The janos command is not on PATH.' { [void](Add-JanOSToPath) } $null }
        $checked++
        if ($state['Shortcuts'] -and -not (Test-Path -LiteralPath (Join-Path $StartMenuDir 'JanOS status.lnk'))) { & $add 'The Start menu shortcuts are missing.' { New-JanOSShortcuts } $null }
    }
    # tasks of the extras
    $tasks = @(
        @{ On = $state['UpdateNotice']; Name = $TaskNames.Update; Fix = { Set-UpdateNotice $true } },
        @{ On = $state['AppearanceAuto']; Name = $TaskNames.Appearance; Fix = { $a = (Read-State $UserStateFile)['AppearanceAuto']; [void](Set-AppearanceMode 'auto' $a.Light $a.Dark) } },
        @{ On = $state['LookAuto']; Name = $TaskNames.Look; Fix = { [void](Set-Look 'auto') } },
        @{ On = @($state['Watches'] | Where-Object { $_ }).Count; Name = $TaskNames.Watch; Fix = { Register-JanOSTask $TaskNames.Watch 'watch check -Notify' @((New-LogonTrigger 'PT3M'), (New-ScheduledTaskTrigger -Daily -At '09:00'), (New-ScheduledTaskTrigger -Daily -At '18:00')) 'JanOS: checks the web pages you watch and shows a notice when they change.' } },
        @{ On = $state['StartupSound']; Name = $TaskNames.Sound; Fix = { Register-JanOSTask $TaskNames.Sound 'sound play' @(New-LogonTrigger) 'JanOS: plays your startup sound when you sign in.' } }
    )
    if ((Get-OldStyleJanOSTasks).Count -and (Get-CSharpCompiler)) {
        $checked++
        & $add 'Some JanOS tasks open a terminal window at sign-in.' { [void](Update-JanOSTaskActions) } $null
    }
    foreach ($t in $tasks) {
        if (-not $t.On) { continue }
        $checked++
        if (-not (Test-JanOSTask $t.Name)) { & $add "The task `"$($t.Name)`" is missing." $t.Fix $null }
    }
    if ($state['StartupSound']) { $checked++; if (-not (Test-Path -LiteralPath $SoundFile)) { & $add 'The startup sound file is missing. Set it again: janos sound "<file.wav>"' $null $null } }
    if ($state['MacKeys']) { $checked++; if (-not (Test-MacKeysInPlace)) { & $add 'The Mac keyboard shortcuts are missing from PowerToys.' { if (Set-MacKeys $true) { throw 'not added' } } $null } }
    # boot logo, dots, boot guard (administrator to fix)
    if ($m['BootLogo'] -or $m['SpinnerSet']) {
        $checked++
        $line = Get-GuardLastLine
        if ($line -match 'FAILED') {
            $steps = @('Guard')
            if ($line -match 'dots: FAILED') { $steps = @('Spinner', 'Guard') }
            & $add "The boot guard reported a problem: $line" $null $steps
        } elseif ($m['Guard']) {
            $last = $null
            if ($line -match '^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d) ') { $last = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) }
            $boot = $null
            try { $boot = (Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).LastBootUpTime } catch { }
            if ($boot -and ((Get-Date) - $boot).TotalMinutes -gt 5 -and (-not $last -or $last -lt $boot)) {
                & $add 'The boot guard did not run since the PC last started.' $null @('Guard')
            }
        }
    }

    Write-Host ''
    if (-not $problems.Count) {
        Write-Host "  All good: $checked checks passed." -ForegroundColor Green
        Write-Host ''
        return 0
    }
    foreach ($p in $problems) {
        $how = 'fix by hand'
        if ($p.Fix) { $how = 'can fix' } elseif ($p.Admin.Count) { $how = 'can fix (administrator)' }
        Write-Host ('  ! {0}  [{1}]' -f $p.Text, $how) -ForegroundColor Yellow
    }
    Write-Host ''
    $fixable = @($problems | Where-Object { $_.Fix -or $_.Admin.Count })
    if ($fixable.Count -and $script:DryRunMode) { Write-Host '  [dry run] nothing fixed.' -ForegroundColor DarkGray }
    elseif ($fixable.Count -and (Confirm-Choice "Fix $($fixable.Count) of them now?" $true)) {
        foreach ($p in $fixable | Where-Object { $_.Fix }) { Invoke-Step $p.Text $p.Fix }
        $admin = @($fixable | ForEach-Object { $_.Admin } | Where-Object { $_ } | Select-Object -Unique)
        if ($admin.Count) { Invoke-Step 'Administrator part' { $c = Invoke-AdminPart 'install-admin.ps1' $admin; if ($c) { throw "the administrator part ended with code $c" } } }
        if ($script:Failures) { Write-Log 'Some fixes did not work (see above).' 'Yellow' } else { Write-Log 'Fixed.' 'Green' }
    }
    Write-Host '  Still not right? janos report makes a zip you can attach to a bug report.' -ForegroundColor DarkGray
    Write-Host ''
    return [int]([bool]$script:Failures -or ($problems.Count -gt $fixable.Count))
}

# ---------------------------------------------------------------- report: one zip for a bug report
# The Mac desktop's own watchdog writes a line to bin\shell.log each time its interface stops answering for a second or
# more (a click or a menu then does nothing until it answers again), and a crash dump (travou-*.dmp) for a long one.
# Returns the count and the longest since the desktop started, or $null when there is no log.
function Get-MacDesktopFreeze {
    $log = Join-Path $DesktopDir 'bin\shell.log'
    if (-not (Test-Path -LiteralPath $log)) { return $null }
    $lines = @(Get-Content -LiteralPath $log -Encoding UTF8 -ErrorAction SilentlyContinue)
    if (-not $lines.Count) { return $null }
    $ms = @($lines | ForEach-Object { if ($_ -match '^\d\d:\d\d:\d\d sentinela: a interface voltou depois de (\d+) ms') { [int]$Matches[1] } })
    [pscustomobject]@{
        Count     = $ms.Count
        LongestMs = [int]($ms | Measure-Object -Maximum).Maximum
        Since     = if ($lines[0] -match '^(\d\d:\d\d)') { $Matches[1] } else { '?' }
    }
}

function New-JanOSReport {
    param([scriptblock]$Status)
    $stamp = Get-Date -Format 'yyyyMMdd-HHmm'
    $dest = Join-Path ([Environment]::GetFolderPath('Desktop')) "JanOS-report-$stamp.zip"
    $tmp = Join-Path $env:TEMP "janos-report-$stamp"
    New-Item -ItemType Directory -Force $tmp | Out-Null
    try {
        foreach ($f in @(@($script:LogFile, 'install.log'), @((Join-Path $UserDir 'hackbgrt-setup-log.txt'), 'hackbgrt-setup-log.txt'),
                @((Join-Path $MachineDir 'guard.log'), 'guard.log'), @($UserStateFile, 'state-user.json'), @($MachineStateFile, 'state-machine.json'))) {
            if ($f[0] -and (Test-Path -LiteralPath $f[0])) { Copy-Item -LiteralPath $f[0] -Destination (Join-Path $tmp $f[1]) -ErrorAction SilentlyContinue }
        }
        if ($Status) { (& $Status 6>&1 | Out-String -Width 200) | Set-Content -LiteralPath (Join-Path $tmp 'status.txt') -Encoding UTF8 }
        # the Mac desktop's own logs and freeze dumps: what its author needs for a freeze or a crash
        $deskBin = Join-Path $DesktopDir 'bin'
        if (Test-Path -LiteralPath $deskBin) {
            $deskDir = Join-Path $tmp 'mac-desktop'
            New-Item -ItemType Directory -Force $deskDir | Out-Null
            Get-ChildItem -LiteralPath $deskBin -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*.log' -or $_.Name -like 'versao.txt' } |
                Copy-Item -Destination $deskDir -ErrorAction SilentlyContinue
            Get-ChildItem -LiteralPath $deskBin -Filter 'travou-*.dmp' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 3 |
                Copy-Item -Destination $deskDir -ErrorAction SilentlyContinue
        }
        $win = Get-WindowsInfo
        $lines = @(
            "JanOS $JanOSVersion",
            "$($win.Name) build $($win.Build), 64-bit: $($win.Is64), firmware: $(if ($win.Uefi) { 'UEFI' } else { 'Legacy BIOS' })",
            "BitLocker on: $(Test-BitLockerOn)",
            "PowerShell $($PSVersionTable.PSVersion)",
            "Mac desktop installed: $(Test-MacDesktop), running: $(Test-MacDesktopRunning)",
            "PowerToys: $(if (Find-PowerToys) { 'installed' } else { 'not installed' })",
            "JanOS tasks: $((@($TaskNames.Values) + $GuardTaskName | Where-Object { Test-JanOSTask $_ }) -join ', ')"
        )
        $lines | Set-Content -LiteralPath (Join-Path $tmp 'system.txt') -Encoding UTF8
        Compress-Archive -Path (Join-Path $tmp '*') -DestinationPath $dest -Force
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Log "Report saved: $dest" 'Green'
    Write-Host '  It has the JanOS logs and settings, the Mac desktop''s logs and its newest freeze dumps (mac-desktop folder: the dumps hold' -ForegroundColor DarkGray
    Write-Host '  some of its memory), and your Windows user name in file paths. Look inside before you share it.' -ForegroundColor DarkGray
    return 0
}

# ---------------------------------------------------------------- uninstall of the extras
# What the lock screen knows about you (the PIN's hash, the numbers of your face) and the face files go with JanOS.
function Remove-LockScreenData {
    $own = @(Get-ChildItem -Path (Join-Path $UserDir 'lock.dat*') -File -Force -ErrorAction SilentlyContinue)
    $models = Join-Path $UserDir 'models'
    if (-not $own.Count -and -not (Test-Path -LiteralPath $models)) { return }
    Invoke-Change 'remove the PIN and face of the JanOS lock screen' {
        foreach ($f in $own) { Remove-Item -LiteralPath $f.FullName -Force }
        if (Test-Path -LiteralPath $models) { Get-ChildItem -LiteralPath $models -Filter '*.onnx*' -File | Remove-Item -Force; if (-not (Get-ChildItem -LiteralPath $models -Force)) { Remove-Item -LiteralPath $models } }
    }
}

function Remove-JanOSExtras {
    $state = Read-State $UserStateFile
    foreach ($n in $TaskNames.Values) {
        if (Test-JanOSTask $n) { Invoke-Change "remove the task `"$n`"" { Unregister-JanOSTask $n } }
    }
    if ($state['DesktopChoice'] -or (Test-JanOSDesktopRunning) -or (Get-ScheduledTask -TaskName $JanOSDesktopTask -ErrorAction SilentlyContinue)) {
        Invoke-Change 'remove JanOS Desktop (the Windows taskbar comes back; the Mac desktop starts again if it is installed)' {
            Stop-JanOSDesktop
            Unregister-ScheduledTask -TaskName $JanOSDesktopTask -Confirm:$false -ErrorAction SilentlyContinue
            $off = $state['MacTaskOff']
            foreach ($k in 'DesktopChoice', 'MacTaskOff', 'DesktopIconsShown') { $state.Remove($k) | Out-Null }
            Save-State $state $UserStateFile
            if (Test-MacDesktop) {
                if ($off) { Enable-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue | Out-Null }
                Start-MacDesktop
            }
        }
    }
    Remove-LockScreenData
    [void](Set-AppearanceMode 'off')
    if ($state['MacKeys']) {
        [void](Set-MacKeys $false)
        if ($state['PowerToysInstalledByJanOS']) { Write-Log '  PowerToys stays installed (remove it in Settings > Apps if you do not use it).' }
    }
    if (Test-Path -LiteralPath $SoundFile) { Invoke-Change 'remove the startup sound' { Remove-Item -LiteralPath $SoundFile -Force } }
    if (-not $script:DryRunMode) {
        $state = Read-State $UserStateFile
        foreach ($k in 'UpdateNotice', 'LookAuto', 'StartupSound', 'PowerToysInstalledByJanOS', 'Watches') { $state.Remove($k) | Out-Null }
        Save-State $state $UserStateFile
    }
    if ($state['OptimizeBefore']) { [void](Set-Optimize 'off') }
    if ($state['AccentBefore']) { [void](Set-MacAccent 'default') }
    if (-not $script:DryRunMode) {
        $state = Read-State $UserStateFile
        Save-State $state $UserStateFile
    }
}

# ---------------------------------------------------------------- Windows updates, without opening Settings
function Write-Row {
    param([string]$Name, [string]$Text, $Ok)
    $color = 'Gray'
    if ($Ok -eq $true) { $color = 'Green' } elseif ($Ok -eq $false) { $color = 'Yellow' }
    Write-Host ('  {0,-17}' -f $Name) -NoNewline
    Write-Host $Text -ForegroundColor $color
}

# The updates Windows Update offers this PC that are not installed (no administrator needed to look).
function Find-WindowsUpdates {
    $session = New-Object -ComObject Microsoft.Update.Session
    $session.ClientApplicationID = 'JanOS'
    $result = $session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0")
    $list = @()
    foreach ($u in $result.Updates) { $list += [pscustomobject]@{ Title = [string]$u.Title; SizeMB = [math]::Round($u.MaxDownloadSize / 1MB) } }
    return $list
}

# janos windows-update: checks Windows Update, then downloads and installs what it offers (one administrator prompt).
# -Notify (the task, or -Yes): no questions; a notice says what happened.
function Invoke-WindowsUpdate {
    param([switch]$Notify)
    if (-not $Notify) { Write-Host '  Checking Windows Update (this can take a few minutes)...' }
    try { $updates = @(Find-WindowsUpdates) }
    catch { Write-Log "Could not check Windows Update: $($_.Exception.Message)" 'Yellow'; return 1 }
    if (-not $updates.Count) {
        if (-not $Notify) { Write-Host '  Windows is up to date.' -ForegroundColor Green }
        return 0
    }
    if (-not $Notify) {
        Write-Host "  $($updates.Count) update(s) available:" -ForegroundColor White
        foreach ($u in $updates) { Write-Host ('    - {0}{1}' -f $u.Title, $(if ($u.SizeMB) { " ($($u.SizeMB) MB)" } else { '' })) }
        if (-not (Confirm-Choice 'Download and install them now (you accept their Microsoft license terms)?' $true)) { return 0 }
    }
    $code = Invoke-AdminPart 'install-admin.ps1' @('WindowsUpdate')
    $last = @(Get-Content -LiteralPath $script:LogFile -Tail 5 -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Windows Update:' }) | Select-Object -Last 1
    if ($code) {
        [void](Show-JanOSToast 'Windows updates' 'Some updates could not be installed. Run: janos windows-update')
        return 1
    }
    if ($last -match 'restart') { [void](Show-JanOSToast 'Windows updates installed' 'Restart the PC to finish installing them.') }
    else { [void](Show-JanOSToast 'Windows updates installed' "$($updates.Count) update(s) installed.") }
    return 0
}

# ---------------------------------------------------------------- private folders (macOS 27.3): Defender's Controlled folder access
# Apps you have not allowed cannot change Documents, Pictures, Desktop and the other protected folders, which also
# keeps AI agents and ransomware out of them. Windows shows a notice when it blocks an app; allow it with janos.
function Get-FolderProtection {
    try {
        $p = Get-MpPreference -ErrorAction Stop
        $mode = switch ([int]$p.EnableControlledFolderAccess) { 1 { 'on' } 2 { 'audit only' } 3 { 'on (disk sectors only)' } 4 { 'audit (disk sectors)' } default { 'off' } }
        # Windows shows these lists only to an administrator; otherwise they hold one "N/A: ..." line
        $apps = @($p.ControlledFolderAccessAllowedApplications | Where-Object { $_ -and $_ -notlike 'N/A*' })
        $dirs = @($p.ControlledFolderAccessProtectedFolders | Where-Object { $_ -and $_ -notlike 'N/A*' })
        return [pscustomobject]@{ Mode = $mode; On = ([int]$p.EnableControlledFolderAccess -eq 1); Allowed = $apps; Folders = $dirs }
    } catch { return $null }
}

# janos protect folders [status] | on | off | allow <program.exe>
function Set-FolderProtection {
    param([string]$Action, [string]$App = '')
    $now = Get-FolderProtection
    switch ($Action.ToLower()) {
        { $_ -in '', 'status' } {
            if (-not $now) { Write-Host '  Private folders need Microsoft Defender, which is not available (another antivirus may be in charge).' -ForegroundColor Yellow; return 1 }
            Write-Row 'Private folders' $now.Mode $(if ($now.On) { $true } else { $null })
            Write-Row 'Protected' 'Documents, Pictures, Videos, Music, Desktop, Favorites' $null
            foreach ($f in $now.Folders) { Write-Row '' $f $null }
            Write-Row 'Allowed apps' $(if ($now.Allowed.Count) { $now.Allowed[0] } else { 'none you added (Microsoft and trusted apps are always allowed)' }) $null
            foreach ($a in @($now.Allowed | Select-Object -Skip 1)) { Write-Row '' $a $null }
            return 0
        }
        'on' {
            if (-not $now) { Write-Log 'Private folders need Microsoft Defender, which is not available.' 'Yellow'; return 1 }
            Write-Host 'Private folders: apps you have not allowed cannot change Documents, Pictures, Videos, Music and Desktop.'
            Write-Host 'When Windows blocks an app you trust, allow it: janos protect folders allow "C:\path\to\app.exe"'
            $c = Invoke-AdminPart 'install-admin.ps1' @('FoldersOn')
            return [int]([bool]$c)
        }
        'off' { $c = Invoke-AdminPart 'install-admin.ps1' @('FoldersOff'); return [int]([bool]$c) }
        'allow' {
            if (-not $App -or -not (Test-Path -LiteralPath $App -PathType Leaf) -or $App -notlike '*.exe') { Write-Host 'Use: janos protect folders allow "C:\path\to\app.exe"'; return 1 }
            $c = Invoke-AdminPart 'install-admin.ps1' @('FoldersAllow') -Data (Resolve-Path -LiteralPath $App).Path
            return [int]([bool]$c)
        }
        default { Write-Host 'Use: janos protect folders [status] | on | off | allow "C:\path\to\app.exe"'; return 1 }
    }
}

# ---------------------------------------------------------------- privacy report (macOS 27.3 transparency indicator)
# Which apps used the camera, microphone, location or screen capture, and when - Windows keeps this per app.
function ConvertFrom-FileTimeValue {
    param($Value)
    if (-not $Value -or [int64]$Value -le 0) { return $null }
    try { return [datetime]::FromFileTime([int64]$Value) } catch { return $null }
}

function Get-PrivacyUse {
    $root = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore'
    $caps = [ordered]@{ webcam = 'Camera'; microphone = 'Microphone'; location = 'Location'; graphicsCaptureProgrammatic = 'Screen capture' }
    $rows = @()
    foreach ($cap in $caps.Keys) {
        $base = Join-Path $root $cap
        if (-not (Test-Path $base)) { continue }
        $keys = @(Get-ChildItem $base -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -ne 'NonPackaged' })
        $keys += @(Get-ChildItem (Join-Path $base 'NonPackaged') -ErrorAction SilentlyContinue)
        foreach ($k in $keys) {
            $p = Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue
            $start = ConvertFrom-FileTimeValue $p.LastUsedTimeStart
            if (-not $start) { continue }
            $stop = ConvertFrom-FileTimeValue $p.LastUsedTimeStop
            $name = $k.PSChildName -replace '#', '\'
            if ($name -match '\\') { $name = [IO.Path]::GetFileName($name) } else { $name = ($name -split '_')[0] }
            $rows += [pscustomobject]@{ What = $caps[$cap]; App = $name; Last = $start; Now = (-not $stop -or $stop -lt $start) }
        }
    }
    return @($rows | Sort-Object Last -Descending)
}

function Show-PrivacyReport {
    param([int]$Days = 30)
    $since = (Get-Date).AddDays(-$Days)
    $all = @(Get-PrivacyUse)
    $rows = @($all | Where-Object { $_.Now -or $_.Last -ge $since })
    Write-Host ''
    Write-Host "  Privacy: apps that used your camera, microphone, location or screen in the last $Days days" -ForegroundColor White
    if (-not $rows.Count) {
        Write-Host '  none' -ForegroundColor Green
        $rows = @($all | Select-Object -First 5)
        if ($rows.Count) { Write-Host '  Before that:' -ForegroundColor DarkGray }
    }
    foreach ($r in $rows) {
        $when = $(if ($r.Now) { 'IN USE NOW' } else { $r.Last.ToString('yyyy-MM-dd HH:mm') })
        # long app names are cut so the date column stays apart
        $app = [string]$r.App
        if ($app.Length -gt 32) { $app = $app.Substring(0, 29) + '...' }
        Write-Host ('  {0,-15}{1,-34}' -f $r.What, $app) -NoNewline
        Write-Host $when -ForegroundColor $(if ($r.Now) { 'Yellow' } else { 'Gray' })
    }
    $f = Get-FolderProtection
    if ($f) {
        Write-Host ''
        Write-Row 'Private folders' $(if ($f.On) { "on, $($f.Allowed.Count) app(s) allowed" } else { 'off (janos protect folders on)' }) $(if ($f.On) { $true } else { $null })
    }
    Write-Host ''
    Write-Host '  Change what an app may use: Settings > Privacy & security.' -ForegroundColor DarkGray
    Write-Host ''
    return 0
}

# ---------------------------------------------------------------- watch a web page (like Safari's Notify Me)
$WatchTask = $TaskNames.Watch

function Get-PageText {
    param([string]$Url)
    $html = (Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $Url -TimeoutSec 30).Content
    $t = [regex]::Replace($html, '(?is)<(script|style|noscript)[^>]*>.*?</\1>', ' ')
    $t = [regex]::Replace($t, '(?s)<[^>]+>', ' ')
    $t = [Net.WebUtility]::HtmlDecode($t)
    return ([regex]::Replace($t, '\s+', ' ')).Trim()
}

# What is noted about a page: with -Find, whether that text is on it; without, a fingerprint of its whole text.
function Get-PageMark {
    param([string]$Text, [string]$Find)
    if ($Find) { return [string]($Text.IndexOf($Find, [StringComparison]::OrdinalIgnoreCase) -ge 0) }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))) -replace '-', '') } finally { $sha.Dispose() }
}

# janos watch add <url> ["text"] | list | remove <number> | check (used by the task)
function Invoke-PageWatch {
    param([string]$Action, [string]$Url = '', [string]$Find = '', [switch]$Notify)
    $state = Read-State $UserStateFile
    $list = New-Object System.Collections.ArrayList
    foreach ($w in @($state['Watches'])) { if ($w) { [void]$list.Add($w) } }
    switch ($Action.ToLower()) {
        'add' {
            if ($Url -notmatch '^https?://') { Write-Host 'Use: janos watch add https://shop.example/item "In stock"   (the text is optional)'; return 1 }
            try { $text = Get-PageText $Url } catch { Write-Log "Could not open that page: $($_.Exception.Message)" 'Red'; return 1 }
            $mark = Get-PageMark $text $Find
            Invoke-Change "watch $Url (task `"$WatchTask`", twice a day)" {
                [void]$list.Add([pscustomobject]@{ Url = $Url; Find = $Find; Mark = $mark; Checked = (Get-Date -Format 'yyyy-MM-dd HH:mm') })
                $state['Watches'] = @($list)
                Save-State $state $UserStateFile
                if (-not (Test-JanOSTask $WatchTask)) {
                    Register-JanOSTask $WatchTask 'watch check -Notify' @((New-LogonTrigger 'PT3M'), (New-ScheduledTaskTrigger -Daily -At '09:00'), (New-ScheduledTaskTrigger -Daily -At '18:00')) 'JanOS: checks the web pages you watch and shows a notice when they change.'
                }
            }
            if ($script:DryRunMode) { return 0 }
            if ($Find) { Write-Log ("Watching {0}: you get a notice when `"{1}`" {2}." -f $Url, $Find, $(if ($mark -eq 'True') { 'goes away' } else { 'shows up' })) 'Green' }
            else { Write-Log "Watching $Url : you get a notice when the page changes (checked twice a day)." 'Green' }
            return 0
        }
        { $_ -in '', 'list' } {
            if (-not $list.Count) { Write-Host '  No pages watched. Add one: janos watch add <url> ["text"]'; return 0 }
            $i = 1
            foreach ($w in $list) { Write-Host ('  {0}. {1}{2}  (checked {3})' -f $i, $w.Url, $(if ($w.Find) { "  `"$($w.Find)`"" } else { '' }), $w.Checked); $i++ }
            return 0
        }
        'remove' {
            $n = 0
            if (-not [int]::TryParse($Url, [ref]$n) -or $n -lt 1 -or $n -gt $list.Count) { Write-Host 'Use: janos watch remove <number from janos watch list>'; return 1 }
            Invoke-Change "stop watching $($list[$n - 1].Url)" {
                $list.RemoveAt($n - 1)
                $state['Watches'] = @($list)
                Save-State $state $UserStateFile
                if (-not $list.Count) { Unregister-JanOSTask $WatchTask }
                Write-Log 'Removed.' 'Green'
            }
            return 0
        }
        'check' {
            foreach ($w in $list) {
                try { $text = Get-PageText $w.Url } catch { continue }
                $mark = Get-PageMark $text $w.Find
                if ($mark -ne $w.Mark) {
                    $what = 'The page changed.'
                    if ($w.Find) { $what = $(if ($mark -eq 'True') { "`"$($w.Find)`" is on the page now." } else { "`"$($w.Find)`" is gone from the page." }) }
                    if ($Notify) { [void](Show-JanOSToast 'A page you watch changed' "$what $($w.Url)") } else { Write-Host "  $($w.Url): $what" -ForegroundColor Yellow }
                    $w.Mark = $mark
                }
                $w.Checked = Get-Date -Format 'yyyy-MM-dd HH:mm'
            }
            $state['Watches'] = @($list)
            Save-State $state $UserStateFile
            if (-not $Notify) { Write-Host "  Checked $($list.Count) page(s)." }
            return 0
        }
        default { Write-Host 'Use: janos watch add <url> ["text"] | list | remove <number> | check'; return 1 }
    }
}

# ---------------------------------------------------------------- optimize: snappier, lighter (all undone by "janos optimize off")
# Only per-account settings Windows itself offers; each old value is noted first, so "off" puts it back exactly.
$OptimizeTweaks = @(
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize'; Name = 'StartupDelayInMSec'; Value = 0; Type = 'DWord'; Text = 'start your sign-in apps without the 10-second wait' },
    @{ Path = 'HKCU:\Control Panel\Desktop'; Name = 'MenuShowDelay'; Value = '100'; Type = 'String'; Text = 'open Windows menus faster (100 ms instead of 400)' },
    @{ Path = 'HKCU:\System\GameConfigStore'; Name = 'GameDVR_Enabled'; Value = 0; Type = 'DWord'; Text = 'stop the Game Bar recording games in the background' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\GameDVR'; Name = 'AppCaptureEnabled'; Value = 0; Type = 'DWord'; Text = '' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; Name = 'SubscribedContent-338389Enabled'; Value = 0; Type = 'DWord'; Text = 'stop Windows tips and suggestions running in the background' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; Name = 'SystemPaneSuggestionsEnabled'; Value = 0; Type = 'DWord'; Text = '' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; Name = 'SoftLandingEnabled'; Value = 0; Type = 'DWord'; Text = '' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; Name = 'SubscribedContent-310093Enabled'; Value = 0; Type = 'DWord'; Text = '' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; Name = 'SubscribedContent-338388Enabled'; Value = 0; Type = 'DWord'; Text = '' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; Name = 'SilentInstalledAppsEnabled'; Value = 0; Type = 'DWord'; Text = 'stop Windows installing suggested apps by itself' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\SearchSettings'; Name = 'IsDynamicSearchBoxEnabled'; Value = 0; Type = 'DWord'; Text = 'no daily pictures and news in the search box' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'; Name = 'EnableTransparency'; Value = 0; Type = 'DWord'; Text = 'turn off Windows transparency (less work for the graphics chip)' },
    @{ Path = 'HKCU:\Control Panel\Desktop\WindowMetrics'; Name = 'MinAnimate'; Value = '0'; Type = 'String'; Text = 'open, minimize and maximize windows without the slow animation' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'; Name = 'TaskbarAnimations'; Value = 0; Type = 'DWord'; Text = '' },
    @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search'; Name = 'BingSearchEnabled'; Value = 0; Type = 'DWord'; Text = 'no web results in Windows search (less work in the background)' }
)

# how busy this PC is, in one line: what "before" and "now" compare
function Get-PCLoad {
    $parts = @()
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
    if ($os) { $parts += [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:0.0} of {1:0.0} GB of memory in use', ($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1MB, $os.TotalVisibleMemorySize / 1MB) }
    $parts += "$(@(Get-Process).Count) processes"
    return ($parts -join ', ')
}

# janos optimize on, and the installer: applies $OptimizeTweaks, noting the values from before
function Enable-Optimize {
    $state = Read-State $UserStateFile
    if (-not $state['OptimizeStart']) { $state['OptimizeStart'] = "$(Get-PCLoad) ($((Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)))" }
    $state.Remove('OptimizeOff') | Out-Null
    $before = @{}
    if ($state['OptimizeBefore']) { foreach ($p in $state['OptimizeBefore'].PSObject.Properties) { $before[$p.Name] = $p.Value } }
    foreach ($t in $OptimizeTweaks) {
        $id = "$($t.Path)|$($t.Name)"
        if (-not $before.ContainsKey($id)) { $before[$id] = (Get-ItemProperty -Path $t.Path -Name $t.Name -ErrorAction SilentlyContinue).($t.Name) }
        if (-not (Test-Path $t.Path)) { New-Item -Path $t.Path -Force | Out-Null }
        Set-ItemProperty -Path $t.Path -Name $t.Name -Value $t.Value -Type $t.Type
    }
    $state['OptimizeBefore'] = [pscustomobject]$before
    $state['Optimize'] = $true
    Save-State $state $UserStateFile
    # the small native shield, when this JanOS has a newer one; building it stops the one that runs
    if ($state['Protect'] -and (Test-ProtectWatchRunning)) { [void](Build-ProtectWatcher); if (-not (Test-ProtectWatchRunning)) { Restart-ProtectShield } }
}

function Get-ProcessMemoryMB {
    param([string[]]$Names)
    $p = @(Get-Process -Name $Names -ErrorAction SilentlyContinue)
    if (-not $p.Count) { return $null }
    return [math]::Round((($p | Measure-Object WorkingSet64 -Sum).Sum / 1MB))
}

# janos optimize [status] | on | off
function Set-Optimize {
    param([string]$Action)
    $state = Read-State $UserStateFile
    switch ($Action.ToLower()) {
        'on' {
            Write-Host 'JanOS will:' -ForegroundColor White
            foreach ($t in $OptimizeTweaks) { if ($t.Text) { Write-Host "  - $($t.Text)" } }
            Write-Host '  - keep JanOS Protect as a small native program (a few MB instead of ~80 MB)'
            Invoke-Change 'apply them (janos optimize off undoes them)' {
                Enable-Optimize
                Write-Log 'Optimized. The menu and sign-in changes take effect at your next sign-in.' 'Green'
            }
            return 0
        }
        'off' {
            if (-not $state['OptimizeBefore']) { Write-Host 'JanOS optimize is not on.'; return 0 }
            Invoke-Change 'put the settings back as they were before janos optimize' {
                foreach ($p in $state['OptimizeBefore'].PSObject.Properties) {
                    $path, $name = $p.Name -split '\|', 2
                    $t = $OptimizeTweaks | Where-Object { $_.Path -eq $path -and $_.Name -eq $name } | Select-Object -First 1
                    if ($null -eq $p.Value) { Remove-ItemProperty -Path $path -Name $name -ErrorAction SilentlyContinue }
                    elseif ($t) { Set-ItemProperty -Path $path -Name $name -Value $p.Value -Type $t.Type }
                }
                foreach ($k in 'OptimizeBefore', 'Optimize', 'OptimizeStart') { $state.Remove($k) | Out-Null }
                $state['OptimizeOff'] = $true           # an update of JanOS does not turn it on again
                Save-State $state $UserStateFile
                Write-Log 'Back as before.' 'Green'
            }
            return 0
        }
        { $_ -in '', 'status' } {
            Write-Host ''
            Write-Row 'Optimize' $(if ($state['Optimize']) { 'on (janos optimize off to undo)' } else { 'off (janos optimize on)' }) $(if ($state['Optimize']) { $true } else { $null })
            $desk = Get-ProcessMemoryMB @($DesktopProcess)
            if ($null -ne $desk) { Write-Row 'Mac desktop' "$desk MB of memory (the Fast look is the lightest: janos look fast)" $null }
            $f = Get-MacDesktopFreeze
            if ($f) {
                $text = if ($f.Count) { '{0} since it started at {1}, the longest {2:0.0} s (widgets with a clock make them more often)' -f $f.Count, $f.Since, ($f.LongestMs / 1000) } else { "none since it started at $($f.Since)" }
                Write-Row 'Desktop freezes' $text $(if ($f.Count -gt 5) { $false } else { $null })
            }
            $shield = Get-ProcessMemoryMB @('JanOSProtect')
            if ($null -ne $shield) { Write-Row 'JanOS Protect' "$shield MB of memory" $null }
            $os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
            if ($state['OptimizeStart']) { Write-Row 'Before' $state['OptimizeStart'] $null; Write-Row 'Now' (Get-PCLoad) $null }
            elseif ($os) { Write-Row 'PC memory' ('{0:0.0} of {1:0.0} GB in use' -f (($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1MB), ($os.TotalVisibleMemorySize / 1MB)) $null }
            Write-Host ''
            return 0
        }
        default { Write-Host 'Use: janos optimize [status] | on | off'; return 1 }
    }
}

# ---------------------------------------------------------------- the Mac desktop's own uninstaller, answered here
# It asks in Portuguese; JanOS answers (yes, remove; yes, its settings too; Enter) and keeps what it says in the log, so
# no Portuguese question shows. Throws when the Mac desktop is still there afterwards.
function Invoke-DesktopUninstaller {
    param([string]$Tool)
    # its uninstaller asks the desktop to quit and gives up after 20 s; JanOS closes it first, with its update window
    Stop-MacDesktop
    Get-Process -Name "$($DesktopName)Setup" -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$DesktopDir*" } | Stop-Process -Force -ErrorAction SilentlyContinue
    $psi = New-Object Diagnostics.ProcessStartInfo 'powershell.exe', ('-NoProfile -ExecutionPolicy Bypass -File "{0}"' -f $Tool)
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    # The answers' stream uses the console's input encoding; with a UTF-8 one that has a BOM, the BOM goes in
    # front of the first answer and the uninstaller reads it as "no". So: UTF-8 without a BOM while it starts.
    $inBefore = [Console]::InputEncoding
    try { [Console]::InputEncoding = New-Object Text.UTF8Encoding $false } catch { }
    try { $p = [Diagnostics.Process]::Start($psi) } finally { try { [Console]::InputEncoding = $inBefore } catch { } }
    foreach ($answer in 's', 's', '', '') { $p.StandardInput.WriteLine($answer) }   # remove: yes; its settings: yes; Enter
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    if ($script:LogFile) { Add-Content -LiteralPath $script:LogFile -Value ($out -split "`r?`n" | Where-Object { $_ } | ForEach-Object { "    desktop uninstaller: $_" }) -Encoding UTF8 }
    if (Test-MacDesktop) { throw "the Mac desktop is still installed; its uninstaller said: $(($out -split "`r?`n" | Where-Object { $_ } | Select-Object -Last 2) -join ' ')" }
}

# ---------------------------------------------------------------- janos desktop remove: back to the Windows taskbar
# Takes the Mac desktop off this PC and keeps the rest of JanOS. Order: the Mac icons first (their undo tool is in the
# desktop's folder), then the desktop's own uninstaller (its questions are answered here: yes, remove; yes, its
# settings too), then the Windows taskbar and desktop icons as they were. Later installs and updates skip the desktop.
function Remove-MacDesktop {
    $state = Read-State $UserStateFile
    if (-not (Test-MacDesktop)) {
        Write-Host 'The Mac desktop is not installed.'
        if (-not $script:DryRunMode) { $state['Skips'] = @(@($state['Skips']) + 'Desktop', 'Icons' | Where-Object { $_ } | Sort-Object -Unique); Save-State $state $UserStateFile }
        return 0
    }
    Write-Host 'This removes the Mac desktop: menu bar, Dock, Finder, Launchpad, Spotlight and the Mac icons.' -ForegroundColor White
    Write-Host 'The Windows taskbar, Start menu, desktop icons and Windows icons come back. JanOS keeps the boot logo,'
    Write-Host 'the sign-in screen, JanOS Protect and its other parts.'
    if (-not $script:AssumeYes -and -not (Confirm-Choice 'Remove the Mac desktop?' $false)) { Write-Log 'Cancelled, nothing changed.'; return 0 }
    $tool = Join-Path $DesktopDir 'tools\desinstalar.ps1'
    if (-not (Test-Path -LiteralPath $tool)) { Write-Log "The Mac desktop's uninstaller was not found ($tool)." 'Red'; return 1 }

    if ($state['Icons']) {
        Invoke-Step 'Mac icons' {
            $code = Invoke-AdminPart 'uninstall-admin.ps1' @('Icons')
            if ($code) { throw "the administrator part ended with code $code (details in $($script:LogFile))" }
            if (-not $script:DryRunMode) { $state.Remove('Icons') | Out-Null; Save-State $state $UserStateFile }
        }
        if ($script:Failures) { Write-Log 'The Mac icons are still in use, so the Mac desktop stays (its uninstaller needs them undone first).' 'Yellow'; return 1 }
    }
    if ($state['LookAuto']) { Invoke-Change "remove the task `"$($TaskNames.Look)`"" { Unregister-JanOSTask $TaskNames.Look } }

    Invoke-Step 'Mac desktop' {
        Invoke-Change "run the Mac desktop's own uninstaller (it may show a Yes/No box about the icon cache: Yes is fine)" {
            Invoke-DesktopUninstaller $tool
        }
    }
    if ($script:Failures) { return 1 }

    Invoke-Step 'Windows taskbar and desktop icons' {
        Invoke-Change 'put the Windows taskbar and desktop icons back as they were before JanOS' {
            $state = Read-State $UserStateFile
            if ($state.ContainsKey('TaskbarAutoHideBefore')) { Set-TaskbarAutoHide ([bool]$state['TaskbarAutoHideBefore']) } else { Set-TaskbarAutoHide $false }
            # the Windows desktop shows its icons again (a "before" noted by a later install may already say hidden)
            Remove-ItemProperty -Path $ExplorerAdvancedKey -Name HideIcons -ErrorAction SilentlyContinue
            foreach ($k in 'DesktopSettingsBefore', 'TaskbarAutoHideBefore', 'HideIconsBefore', 'DesktopInstalledByJanOS', 'LookAuto', 'LookPlugged', 'Icons') { $state.Remove($k) | Out-Null }
            $state['Skips'] = @(@($state['Skips']) + 'Desktop', 'Icons' | Where-Object { $_ } | Sort-Object -Unique)
            Save-State $state $UserStateFile
            # Explorer reads the desktop-icons setting when it starts
            Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
            if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
        }
    }
    if ($script:Failures) { return 1 }
    # what its uninstaller could not take away: its sign-in task when it was registered as administrator, and files
    # still loaded into open apps (deleted at the next sign-in)
    if (-not $script:DryRunMode -and (Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue)) {
        Unregister-ScheduledTask -TaskName $DesktopTask -Confirm:$false -ErrorAction SilentlyContinue
        if (Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue) {
            Invoke-Step 'Mac desktop task' {
                $code = Invoke-AdminPart 'uninstall-admin.ps1' @('DesktopTask')
                if ($code) { throw "the administrator part ended with code $code" }
            }
        }
    }
    if (-not $script:DryRunMode -and (Test-Path -LiteralPath $DesktopDir)) {
        Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\RunOnce' -Name 'JanOS remove Mac desktop files' -Value ('cmd.exe /c rmdir /s /q "{0}"' -f $DesktopDir)
        Write-Log "  A few of its files are still in use by open apps; they are deleted at your next sign-in." 'DarkGray'
    }
    if (-not $script:DryRunMode) { Write-Log 'The Mac desktop is removed. JanOS updates will not install it again (to have it back: install.cmd).' 'Green' }
    return 0
}
