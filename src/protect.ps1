# JanOS Protect - a light malware shield in the spirit of macOS XProtect, on top of Microsoft Defender.
#   Signatures   JanOS's own list of known bad files (SHA-256, rules\protect-rules.json). A new or changed program in
#                Downloads, on the Desktop or in the Startup folder that matches is moved to the Recycle Bin, with a notice.
#                Microsoft Defender's own signatures keep working underneath, as always.
#                A program from the internet or from a USB drive is also shown to Defender's scanner when it arrives.
#   Behavior     Microsoft Defender's behavior monitoring, plus JanOS's own warnings: a program dressed up as a
#                document (invoice.pdf.exe, a program saved as .pdf, or one inside a ZIP), a name with a hidden reversed
#                character, a script or shortcut that switches protection off or runs something from the internet, a new
#                program set to start at sign-in, a changed hosts file. These are noted in suspicious.log.
#   Allowed      Files you trust: janos protect allow <file> (allowed.txt, by SHA-256).
#   Remediator   When the PC is awake and nobody uses it (once a day): signatures updated, the user folders checked
#                against them, and a Defender quick scan.
#   Updates      The signature list is read from the JanOS repository at every sign-in and every day, apart from
#                JanOS releases, so a new list reaches every PC within a day. Defender updates its own as usual.
# Dot-sourced after common.ps1 and features.ps1. Plain ASCII on purpose (PS 5.1 + no BOM).

$ProtectDir = Join-Path $UserDir 'protect'
$ProtectRulesFile = Join-Path $ProtectDir 'rules.json'
$ProtectLog = Join-Path $ProtectDir 'protect.log'
$ProtectSuspectLog = Join-Path $ProtectDir 'suspicious.log'
$ProtectAllowFile = Join-Path $ProtectDir 'allowed.txt'
$ProtectRulesUrl = "https://raw.githubusercontent.com/$JanOSRepo/main/rules/protect-rules.json"
$ProtectTasks = [ordered]@{ Watch = 'JanOS Protect'; Scan = 'JanOS Protect Remediator' }
$ProtectTestName = 'JanOS-Protect-test.cmd'
$ProtectTestText = "@echo off`r`necho JanOS Protect test file. It is harmless: JanOS Protect moves it to the Recycle Bin to show that it works.`r`n"
# Files that can run or carry something that runs. Others are left alone (and not read).
$RiskyExtensions = @('.exe', '.msi', '.msix', '.appx', '.dll', '.scr', '.com', '.pif', '.bat', '.cmd', '.ps1', '.vbs', '.vbe',
    '.js', '.jse', '.wsf', '.hta', '.lnk', '.jar', '.reg', '.zip', '.7z', '.rar', '.iso', '.img', '.vhd', '.docm', '.xlsm', '.pptm')
$ProtectMaxBytes = 300MB
# The shield runs as a small native program built on this PC from src\JanOSProtect.cs (a few MB of memory instead of
# a PowerShell window's ~80 MB). Without the C# compiler of .NET Framework 4 it falls back to Invoke-ProtectWatch.
$ProtectExe = Join-Path $UserDir 'bin\JanOSProtect.exe'   # built by Build-JanOSProgram

function Write-ProtectLog {
    param([string]$Message, [string]$File = $ProtectLog)
    New-Item -ItemType Directory -Force (Split-Path -Parent $File) | Out-Null
    Add-Content -LiteralPath $File -Value ('{0} {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8
    $lines = @(Get-Content -LiteralPath $File -ErrorAction SilentlyContinue)
    if ($lines.Count -gt 2000) { $lines | Select-Object -Last 1500 | Set-Content -LiteralPath $File -Encoding UTF8 }
}

# ---------------------------------------------------------------- signatures
# A rules file -> @{ Version; Published; Signatures = @{ SHA256 = name } }. Throws on anything malformed, so a bad
# download is never used.
function ConvertFrom-ProtectRules {
    param([string]$Json)
    $o = $Json | ConvertFrom-Json
    if (-not $o.version -or -not ([string]$o.version -as [version])) { throw 'the rules have no valid version' }
    $sigs = @{}
    foreach ($s in @($o.signatures)) {
        $h = ([string]$s.sha256).ToUpper()
        if ($h -notmatch '^[0-9A-F]{64}$') { throw "not a SHA-256: '$($s.sha256)'" }
        $name = [string]$s.name
        if (-not $name) { $name = 'Malware' }
        $sigs[$h] = $name
    }
    return [pscustomobject]@{ Version = [version][string]$o.version; Published = [string]$o.published; Signatures = $sigs }
}

# The newest valid list among the downloaded one and the one that came with JanOS.
function Get-ProtectRules {
    $best = $null
    foreach ($f in @($ProtectRulesFile, (Join-Path $PackageDir 'rules\protect-rules.json'), (Join-Path $AppDir 'rules\protect-rules.json'))) {
        if (-not (Test-Path -LiteralPath $f)) { continue }
        try { $r = ConvertFrom-ProtectRules ([IO.File]::ReadAllText($f)) } catch { continue }
        if (-not $best -or $r.Version -gt $best.Version) { $best = $r }
    }
    if (-not $best) { $best = [pscustomobject]@{ Version = [version]'0.0'; Published = ''; Signatures = @{} } }
    return $best
}

# Reads the list from the JanOS repository; keeps it only if it is valid and newer. Returns a short text.
function Update-ProtectRules {
    $have = Get-ProtectRules
    try {
        $json = (Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $ProtectRulesUrl -TimeoutSec 20).Content
        $new = ConvertFrom-ProtectRules $json
    } catch { return "signatures: could not check ($($_.Exception.Message)); using $($have.Version)" }
    if ($new.Version -le $have.Version) { return "signatures: $($have.Version), up to date" }
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    [IO.File]::WriteAllText($ProtectRulesFile, $json, (New-Object Text.UTF8Encoding($false)))
    return "signatures: updated $($have.Version) -> $($new.Version) ($($new.Signatures.Count) known files)"
}

function Test-RiskyFile {
    param([string]$Path)
    return ($RiskyExtensions -contains [IO.Path]::GetExtension($Path).ToLower())
}

# The signature name when the file is known malware, otherwise $null.
function Find-ProtectMatch {
    param([string]$Path, $Rules)
    if (-not (Test-RiskyFile $Path)) { return $null }
    $f = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $f -or $f.PSIsContainer -or $f.Length -gt $ProtectMaxBytes) { return $null }
    try { $h = Get-FileSha256 $f.FullName } catch { return $null }   # still being written, or locked
    if ((Get-ProtectAllowed) -contains $h) { return $null }
    return $Rules.Signatures[$h]
}

# The SHA-256 of files the user trusts.
function Get-ProtectAllowed {
    return @(Get-Content -LiteralPath $ProtectAllowFile -ErrorAction SilentlyContinue | Where-Object { $_ -match '^[0-9A-Fa-f]{64}' } | ForEach-Object { $_.Substring(0, 64).ToUpper() })
}

# ---------------------------------------------------------------- behavior: what looks wrong, before anyone knows it
function Get-SuspiciousReason {
    param([string]$Path, [string]$StartupDir = '')
    $name = [IO.Path]::GetFileName($Path)
    if ($name.IndexOf([char]0x202E) -ge 0) { return 'its name hides a reversed character, to look like another file type' }
    if ($name -match '\.(pdf|docx?|xlsx?|pptx?|txt|rtf|jpe?g|png|gif|mp3|mp4|mov|zip)\s*\.(exe|scr|com|pif|bat|cmd|js|jse|vbs|vbe|hta|wsf|ps1|lnk)$') { return 'a program named like a document or picture' }
    if ($StartupDir -and $Path.StartsWith($StartupDir, [StringComparison]::OrdinalIgnoreCase) -and (Test-RiskyFile $Path)) { return 'a new program set to start when you sign in' }
    return $null
}

function Move-ToRecycleBin {
    param([string]$Path)
    Add-Type -AssemblyName Microsoft.VisualBasic
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($Path, [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs, [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
}

# One file: known malware -> Recycle Bin and a notice; suspicious -> a notice and a line in suspicious.log.
function Invoke-ProtectFile {
    param([string]$Path, $Rules, [string]$StartupDir = '', [hashtable]$Warned = @{})
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return 'gone' }
    $hit = Find-ProtectMatch $Path $Rules
    $file = [IO.Path]::GetFileName($Path)
    if ($hit) {
        try {
            Move-ToRecycleBin $Path
            Write-ProtectLog "BLOCKED $hit : $Path (moved to the Recycle Bin)"
            [void](Show-JanOSToast 'JanOS Protect blocked a file' "`"$file`" is known malware ($hit). It was moved to the Recycle Bin. Empty the Recycle Bin to delete it.")
            return 'blocked'
        } catch {
            Write-ProtectLog "FOUND $hit : $Path (could not move it: $($_.Exception.Message))"
            [void](Show-JanOSToast 'JanOS Protect found malware' "`"$file`" is known malware ($hit). It could not be moved; delete it yourself.")
            return 'found'
        }
    }
    $why = Get-SuspiciousReason $Path $StartupDir
    if ($why -and -not $Warned.ContainsKey($Path)) {
        $Warned[$Path] = $true
        $h = ''
        try { $h = Get-FileSha256 $Path } catch { }
        Write-ProtectLog ("{0} {1} : {2}" -f $h, $why, $Path) $ProtectSuspectLog
        Write-ProtectLog "SUSPICIOUS $why : $Path"
        [void](Show-JanOSToast 'JanOS Protect: be careful' "`"$file`" looks suspicious: $why. Do not open it unless you know where it came from.")
        return 'suspicious'
    }
    return 'clean'
}

# ---------------------------------------------------------------- places JanOS Protect looks at
function Get-ProtectFolders {
    $downloads = $null
    try { $downloads = (New-Object -ComObject Shell.Application).Namespace('shell:Downloads').Self.Path } catch { }
    if (-not $downloads) { $downloads = Join-Path $env:USERPROFILE 'Downloads' }
    $list = @($downloads, [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Startup'), [Environment]::GetFolderPath('CommonStartup'))
    return @($list | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique)
}

function Get-RunKeyValues {
    $h = @{}
    $p = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue
    if ($p) { foreach ($x in $p.PSObject.Properties) { if ($x.Name -notlike 'PS*') { $h[$x.Name] = [string]$x.Value } } }
    return $h
}

# ---------------------------------------------------------------- the shield: runs at sign-in, as long as you are signed in
function Invoke-ProtectWatch {
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    Write-ProtectLog ('watch started; ' + (Update-ProtectRules))
    $rules = Get-ProtectRules
    $rulesTime = $null
    if (Test-Path -LiteralPath $ProtectRulesFile) { $rulesTime = (Get-Item -LiteralPath $ProtectRulesFile).LastWriteTimeUtc }
    $startup = [Environment]::GetFolderPath('Startup')
    $watchers = @()
    $i = 0
    foreach ($dir in Get-ProtectFolders) {
        $w = New-Object IO.FileSystemWatcher $dir
        $w.IncludeSubdirectories = ($dir -ne [Environment]::GetFolderPath('Desktop'))
        $w.NotifyFilter = [IO.NotifyFilters]'FileName, LastWrite, Size'
        foreach ($ev in 'Created', 'Changed', 'Renamed') { Register-ObjectEvent -InputObject $w -EventName $ev -SourceIdentifier "JanOSProtect$i$ev" | Out-Null }
        $w.EnableRaisingEvents = $true
        $watchers += $w
        $i++
    }
    $pending = @{}
    $warned = @{}
    $run = Get-RunKeyValues
    $lastDay = (Get-Date).Date
    while ($true) {
        $e = Wait-Event -Timeout 2
        while ($e) {
            $path = [string]$e.SourceEventArgs.FullPath
            if ($path -and ((Test-RiskyFile $path) -or (Get-SuspiciousReason $path $startup))) { $pending[$path] = Get-Date }
            Remove-Event -EventIdentifier $e.EventIdentifier
            $e = Get-Event | Select-Object -First 1
        }
        # a file is checked once nobody has written to it for 2 seconds (downloads arrive in pieces)
        foreach ($p in @($pending.Keys)) {
            if (((Get-Date) - $pending[$p]).TotalSeconds -lt 2) { continue }
            $pending.Remove($p)
            try { [void](Invoke-ProtectFile $p $rules $startup $warned) } catch { Write-ProtectLog "error on $p : $($_.Exception.Message)" }
        }
        # programs added to start at sign-in through the registry
        $now = Get-RunKeyValues
        foreach ($k in $now.Keys) {
            if (-not $run.ContainsKey($k) -or $run[$k] -ne $now[$k]) {
                Write-ProtectLog "SUSPICIOUS new sign-in program '$k' : $($now[$k])"
                Write-ProtectLog ("- new sign-in program (Run key) '{0}' : {1}" -f $k, $now[$k]) $ProtectSuspectLog
                [void](Show-JanOSToast 'JanOS Protect: new sign-in program' "`"$k`" was set to start when you sign in. If you did not install something just now, check it in Task Manager > Startup apps.")
            }
        }
        $run = $now
        # a new signature list (the Remediator or another window downloaded it), and a daily update
        if ((Get-Date).Date -ne $lastDay) { $lastDay = (Get-Date).Date; Write-ProtectLog (Update-ProtectRules) }
        if (Test-Path -LiteralPath $ProtectRulesFile) {
            $t = (Get-Item -LiteralPath $ProtectRulesFile).LastWriteTimeUtc
            if ($t -ne $rulesTime) { $rulesTime = $t; $rules = Get-ProtectRules }
        }
    }
}

# ---------------------------------------------------------------- the native shield
# Builds JanOSProtect.exe when it is missing or its source changed. Returns $true when it is ready.
function Build-ProtectWatcher {
    Build-JanOSProgram 'JanOSProtect' -References @('Microsoft.VisualBasic.dll', 'System.IO.Compression.dll') -BeforeReplace { Stop-ProtectWatch }
}

function Get-ProtectRuleFiles { @($ProtectRulesFile, (Join-Path $PackageDir 'rules\protect-rules.json'), (Join-Path $AppDir 'rules\protect-rules.json')) }

function Get-ProtectArguments { @($ProtectDir) + @(Get-ProtectRuleFiles) | ForEach-Object { '"{0}"' -f $_ } }

# The native shield for one job; returns what it wrote. $null without it.
function Invoke-ProtectProgram {
    param([string]$Arguments)
    if (-not (Test-Path -LiteralPath $ProtectExe) -and -not (Build-ProtectWatcher)) { return $null }
    $i = New-Object Diagnostics.ProcessStartInfo $ProtectExe, ((@(Get-ProtectArguments) -join ' ') + ' ' + $Arguments)
    $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true
    $p = [Diagnostics.Process]::Start($i)
    $text = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    return $text
}

# janos protect start (the sign-in task): signatures updated, then the native shield started, or the PowerShell one.
function Start-ProtectShield {
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    Write-ProtectLog (Update-ProtectRules)
    if (Build-ProtectWatcher) {
        $argList = @(Get-ProtectArguments) + @('-janos', ('"{0}"' -f (Get-JanOSScript)))
        try {
            Start-Process -FilePath $ProtectExe -ArgumentList $argList -WindowStyle Hidden -ErrorAction Stop
            return 0
        } catch {
            # Windows decides (for example a Defender attack surface reduction rule): said openly, and the simple watch runs
            Write-ProtectLog "Windows did not let the native shield start ($($_.Exception.Message)); the simple PowerShell watch runs instead"
        }
    }
    Invoke-ProtectWatch
    return 0
}

# ---------------------------------------------------------------- the Remediator: a scan when the PC is idle
function Get-DefenderStatus {
    try {
        $s = Get-MpComputerStatus -ErrorAction Stop
        return [pscustomobject]@{
            On          = [bool]$s.AntivirusEnabled
            RealTime    = [bool]$s.RealTimeProtectionEnabled
            Behavior    = [bool]$s.BehaviorMonitorEnabled
            Signatures  = $s.AntivirusSignatureLastUpdated
            LastQuick   = $s.QuickScanEndTime
        }
    } catch { return $null }
}

function Get-MpCmdRun {
    $p = Join-Path $env:ProgramFiles 'Windows Defender\MpCmdRun.exe'
    if (Test-Path -LiteralPath $p) { return $p }
    return $null
}

function Invoke-ProtectScan {
    param([switch]$Quiet)
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    $msg = Update-ProtectRules
    Write-ProtectLog "remediator: $msg"
    if (-not $Quiet) { Write-Host "  $msg" }
    $rules = Get-ProtectRules
    $startup = [Environment]::GetFolderPath('Startup')
    $count = @{ checked = 0; blocked = 0; suspicious = 0 }
    $out = $null
    if (Build-ProtectWatcher) { $out = Invoke-ProtectProgram ('-janos "{0}" -scan' -f (Get-JanOSScript)) }
    if ($out -match 'checked=(\d+) blocked=(\d+) suspicious=(\d+)') { $count = @{ checked = [int]$Matches[1]; blocked = [int]$Matches[2]; suspicious = [int]$Matches[3] } }
    else {
        foreach ($dir in Get-ProtectFolders) {
            $deep = $dir -ne [Environment]::GetFolderPath('Desktop')
            $files = @(Get-ChildItem -LiteralPath $dir -File -Recurse:$deep -Force -ErrorAction SilentlyContinue | Where-Object { Test-RiskyFile $_.FullName })
            foreach ($f in $files) {
                $count.checked++
                $r = Invoke-ProtectFile $f.FullName $rules $startup @{}
                if ($r -eq 'blocked' -or $r -eq 'found') { $count.blocked++ } elseif ($r -eq 'suspicious') { $count.suspicious++ }
            }
        }
    }
    $line = "checked $($count.checked) programs in your folders: $($count.blocked) known malware, $($count.suspicious) suspicious"
    Write-ProtectLog "remediator: $line"
    if (-not $Quiet) { Write-Host "  $line" }
    $def = Get-DefenderStatus
    $mp = Get-MpCmdRun
    if ($def -and $def.On -and $mp) {
        if (-not $Quiet) { Write-Host '  Microsoft Defender quick scan...' }
        & $mp -SignatureUpdate | Out-Null
        & $mp -Scan -ScanType 1 | Out-Null
        $code = $LASTEXITCODE
        $text = switch ($code) { 0 { 'no threats' } 2 { 'threats found and handled by Microsoft Defender (see Windows Security > Protection history)' } default { "ended with code $code" } }
        Write-ProtectLog "remediator: Defender quick scan: $text"
        if (-not $Quiet) { Write-Host "  Defender quick scan: $text" }
        if ($code -eq 2) { [void](Show-JanOSToast 'JanOS Protect' 'Microsoft Defender found and handled threats. See Windows Security > Protection history.') }
    } elseif (-not $Quiet) { Write-Host '  Microsoft Defender is off (another antivirus may be in charge); its scan was skipped.' -ForegroundColor Yellow }
    $state = Read-State $UserStateFile
    $state['ProtectLastScan'] = (Get-Date).ToString('yyyy-MM-dd HH:mm')
    Save-State $state $UserStateFile
    return 0
}

# ---------------------------------------------------------------- on, off, status, test
function Test-ProtectWatchRunning {
    if (Get-Process JanOSProtect -ErrorAction SilentlyContinue) { return $true }
    [bool](Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'janos\.ps1"?\s+protect (watch|start)\b' })
}

function Stop-ProtectWatch {
    Get-Process JanOSProtect -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'janos\.ps1"?\s+protect (watch|start)\b' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}

function Set-Protect {
    param([bool]$On)
    $state = Read-State $UserStateFile
    if ($On) {
        Invoke-Change "turn on JanOS Protect (tasks `"$($ProtectTasks.Watch)`" at sign-in and `"$($ProtectTasks.Scan)`" when the PC is idle)" {
            Register-JanOSTask $ProtectTasks.Watch 'protect start' @(New-LogonTrigger 'PT30S') 'JanOS Protect: moves known malware in Downloads, Desktop and Startup to the Recycle Bin and warns about suspicious programs.' -NoTimeLimit
            Register-JanOSTask $ProtectTasks.Scan 'protect scan -Quiet' @(New-ScheduledTaskTrigger -Daily -At '13:00') 'JanOS Protect Remediator: when the PC is awake and idle, updates the signatures, checks your folders and runs a Microsoft Defender quick scan.' -WhenIdle
            $state['Protect'] = $true
            Save-State $state $UserStateFile
            if (-not (Test-ProtectWatchRunning)) { Start-ScheduledTask -TaskName $ProtectTasks.Watch }
        }
        if (-not $script:DryRunMode) {
            $def = Get-DefenderStatus
            if (-not $def -or -not $def.On) { Write-Log '  Microsoft Defender is off; JanOS Protect uses only its own signatures then.' 'Yellow' }
            elseif (-not $def.Behavior) { Write-Log '  Defender behavior monitoring is off: turn on Real-time protection in Windows Security.' 'Yellow' }
            Write-Log '  JanOS Protect is on. Try it: janos protect test' 'Green'
        }
    } else {
        Invoke-Change 'turn off JanOS Protect' {
            foreach ($t in $ProtectTasks.Values) { Unregister-JanOSTask $t }
            Stop-ProtectWatch
            $state.Remove('Protect') | Out-Null
            Save-State $state $UserStateFile
        }
    }
    return 0
}

# Puts a harmless file that matches the test signature in Downloads; the shield should move it to the Recycle Bin.
function Invoke-ProtectTest {
    $dir = @(Get-ProtectFolders)[0]
    $path = Join-Path $dir $ProtectTestName
    [IO.File]::WriteAllText($path, $ProtectTestText, (New-Object Text.ASCIIEncoding))
    Write-Host "  Made a harmless test file: $path"
    if (-not (Test-ProtectWatchRunning)) {
        Write-Host '  JanOS Protect is not running, so it is checked here instead.' -ForegroundColor Yellow
        $r = Invoke-ProtectFile $path (Get-ProtectRules)
    } else {
        for ($i = 0; $i -lt 20 -and (Test-Path -LiteralPath $path); $i++) { Start-Sleep -Milliseconds 500 }
        $r = $(if (Test-Path -LiteralPath $path) { 'missed' } else { 'blocked' })
    }
    if ($r -eq 'blocked') { Write-Host '  It works: the test file was moved to the Recycle Bin, with a notice.' -ForegroundColor Green; return 0 }
    Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    Write-Host "  The test file was not blocked ($r). Run: janos doctor" -ForegroundColor Yellow
    return 1
}

# One file, now: JanOS's own checks and Microsoft Defender's scanner. Nothing is moved.
function Invoke-ProtectCheck {
    param([string]$Path)
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { Write-Host 'Use: janos protect check "C:\path\to\file"'; return 1 }
    $full = (Get-Item -LiteralPath $Path -Force).FullName
    $out = Invoke-ProtectProgram ('-check "{0}"' -f $full)
    $q = @(([string]$out).Trim() -split "`t")
    switch ($q[0]) {
        'clean' { Write-Host '  Nothing found. JanOS Protect and Microsoft Defender know nothing bad about this file.' -ForegroundColor Green; return 0 }
        'allowed' { Write-Host '  You allowed this file (janos protect allow).' -ForegroundColor Green; return 0 }
        'malware' { Write-Host "  This is known malware: $($q[1]). Do not open it; delete it." -ForegroundColor Red; return 3 }
        'suspicious' { Write-Host "  Be careful: $($q[1])." -ForegroundColor Yellow; return 4 }
        default { Write-Host '  The file could not be checked.' -ForegroundColor Yellow; return 1 }
    }
}

# A file you trust, by its content: the file itself, or the SHA-256 from the log when it is in the Recycle Bin.
function Set-ProtectAllowed {
    param([string]$What)
    if (-not $What) {
        $l = @(Get-Content -LiteralPath $ProtectAllowFile -ErrorAction SilentlyContinue)
        if ($l.Count) { $l | ForEach-Object { Write-Host "  $_" } } else { Write-Host '  No file is allowed yet. Use: janos protect allow "C:\path\to\file" (or its SHA-256 from the log)' }
        return 0
    }
    if ($What -match '^[0-9A-Fa-f]{64}$') { $h = $What.ToUpper(); $name = '' }
    elseif (Test-Path -LiteralPath $What -PathType Leaf) { $h = (Get-FileSha256 $What).ToUpper(); $name = [IO.Path]::GetFileName($What) }
    else { Write-Host "  There is no such file: $What" -ForegroundColor Yellow; return 1 }
    if ((Get-ProtectAllowed) -notcontains $h) {
        Invoke-Change "allow this file in JanOS Protect: $name $h" {
            New-Item -ItemType Directory -Force $ProtectDir | Out-Null
            Add-Content -LiteralPath $ProtectAllowFile -Value ("$h $name").Trim() -Encoding UTF8
            Write-ProtectLog "allowed by you: $h $name"
        }
    }
    Write-Host '  JanOS Protect leaves this file alone now. Microsoft Defender still decides for itself.' -ForegroundColor Green
    return 0
}

function Show-ProtectStatus {
    $state = Read-State $UserStateFile
    $rules = Get-ProtectRules
    Write-Host ''
    Write-Host '  JanOS Protect' -ForegroundColor White
    if ($state['Protect']) {
        $running = Test-ProtectWatchRunning
        $native = Get-Process JanOSProtect -ErrorAction SilentlyContinue | Select-Object -First 1
        $how = 'PowerShell'
        if ($native) { $how = 'native, {0:0.0} MB of memory' -f ($native.WorkingSet64 / 1MB) }
        Write-Row 'Shield' $(if ($running) { "on ($how), watching Downloads, Desktop, Startup, sign-in programs, the hosts file and USB drives" } else { 'on, but not running now (starts at sign-in)' }) $running
    } else { Write-Row 'Shield' 'off (turn on: janos protect on)' $null }
    Write-Row 'Signatures' ("{0} ({1} known files{2})" -f $rules.Version, $rules.Signatures.Count, $(if ($rules.Published) { ", $($rules.Published)" } else { '' })) $null
    Write-Row 'Remediator' $(if ($state['ProtectLastScan']) { "last scan $($state['ProtectLastScan'])" } else { 'no scan yet (janos protect scan)' }) $null
    $def = Get-DefenderStatus
    if ($def) {
        Write-Row 'Defender' $(if ($def.RealTime) { 'real-time protection on' } else { 'real-time protection OFF' }) $def.RealTime
        Write-Row 'Behavior monitor' $(if ($def.Behavior) { 'on' } else { 'off' }) $def.Behavior
        if ($def.Signatures) { Write-Row 'Defender updates' ('signatures from {0:yyyy-MM-dd}' -f $def.Signatures) (((Get-Date) - $def.Signatures).TotalDays -lt 3) }
    } else { Write-Row 'Defender' 'not available (another antivirus may be in charge)' $null }
    $blocked = @(Get-Content -LiteralPath $ProtectLog -ErrorAction SilentlyContinue | Where-Object { $_ -match ' BLOCKED ' })
    Write-Row 'Blocked so far' "$($blocked.Count) file(s)" $null
    Write-Row 'Allowed by you' "$(@(Get-ProtectAllowed).Count) file(s)" $null
    Write-Host ''
    Write-Host "  Log: $ProtectLog" -ForegroundColor DarkGray
    Write-Host ''
}

# janos protect [status] | on | off | scan | check <file> | allow <file> | update | test | watch (used by the task)
function Invoke-Protect {
    param([string]$Action, [string]$Value = '', [string]$Value2 = '', [switch]$Quiet)
    switch ($Action.ToLower()) {
        '' { Show-ProtectStatus; return 0 }
        'status' { Show-ProtectStatus; return 0 }
        'on' { return (Set-Protect $true) }
        'off' { return (Set-Protect $false) }
        'scan' { return (Invoke-ProtectScan -Quiet:$Quiet) }
        'update' { $m = Update-ProtectRules; Write-ProtectLog $m; Write-Host "  $m"; return 0 }
        'test' { return (Invoke-ProtectTest) }
        'check' { return (Invoke-ProtectCheck $Value) }
        'allow' { return (Set-ProtectAllowed $Value) }
        'watch' { Invoke-ProtectWatch; return 0 }
        'start' { return (Start-ProtectShield) }
        'notify' { [void](Show-JanOSToast $Value $Value2); return 0 }
        'folders' { return (Set-FolderProtection $Value $Value2) }
        default { Write-Host 'Use: janos protect [status] | on | off | scan | check <file> | allow <file> | update | test | folders'; return 1 }
    }
}
