# JanOS Protect - a light malware shield in the spirit of macOS XProtect, on top of Microsoft Defender.
# protect-scan.ps1 has how a file is judged and the quarantine; protect-update.ps1 the signed list and the monthly update.
#   Signatures   JanOS's own list of known bad files (SHA-256) and YARA rules, rules\protect-rules.json. A new or changed
#                program in Downloads, on the Desktop or in the Startup folder that matches is moved to the quarantine,
#                with a notice (by the native shield, without PowerShell's help: to the Recycle Bin).
#                Microsoft Defender's own signatures keep working underneath, as always.
#                A program from the internet or from a USB drive is also shown to Defender's scanner when it arrives.
#   Behavior     Microsoft Defender's behavior monitoring, plus JanOS's own warnings: a program dressed up as a
#                document (invoice.pdf.exe, a program saved as .pdf, or one inside a ZIP), a name with a hidden reversed
#                character, a script or shortcut that switches protection off or runs something from the internet, a new
#                program set to start at sign-in, a changed hosts file. These are noted in suspicious.log.
#   Allowed      Files you trust: janos protect allow <file> (allowed.txt, by SHA-256).
#   Remediator   When the PC is awake and nobody uses it (once a day): signatures updated, the user folders checked
#                against them, and a Defender quick scan.
#   Updates      The signed list is read from the JanOS repository at every sign-in and every day, apart from JanOS
#                releases, so a new list reaches every PC within a day, and everything together once a month.
# Dot-sourced after common.ps1 and features.ps1. Plain ASCII on purpose (PS 5.1 + no BOM).

$ProtectDir = Join-Path $UserDir 'protect'
$ProtectRulesFile = Join-Path $ProtectDir 'rules.json'
$ProtectLog = Join-Path $ProtectDir 'protect.log'
$ProtectSuspectLog = Join-Path $ProtectDir 'suspicious.log'
$ProtectAllowFile = Join-Path $ProtectDir 'allowed.txt'
$ProtectTasks = [ordered]@{ Watch = 'JanOS Protect'; Scan = 'JanOS Protect Remediator'; Monthly = 'JanOS Protect Monthly Update' }
$ProtectTestName = 'JanOS-Protect-test.cmd'
$ProtectTestText = "@echo off`r`necho JanOS Protect test file. It is harmless: JanOS Protect moves it to the Recycle Bin to show that it works.`r`n"
# Files that can run or carry something that runs. Others are left alone (and not read).
$RiskyExtensions = @('.exe', '.msi', '.msix', '.appx', '.dll', '.scr', '.com', '.pif', '.bat', '.cmd', '.ps1', '.vbs', '.vbe',
    '.js', '.jse', '.wsf', '.hta', '.lnk', '.jar', '.reg', '.zip', '.7z', '.rar', '.iso', '.img', '.vhd', '.docm', '.xlsm', '.pptm')
$ProtectMaxBytes = 300MB
# The shield runs as a small native program built on this PC from src\JanOSProtect.cs (a few MB of memory instead of
# a PowerShell window's ~80 MB). Without the C# compiler of .NET Framework 4, or where Windows does not let a new
# unsigned program run (Defender's rule against ransomware), Invoke-ProtectWatch does the same as an open script.
$ProtectExe = Join-Path $UserDir 'bin\JanOSProtect.exe'   # built by Build-JanOSProgram

. (Join-Path $PSScriptRoot 'protect-scan.ps1')
. (Join-Path $PSScriptRoot 'protect-update.ps1')

# ---------------------------------------------------------------- what JanOS Settings shows while something runs (-Progress)
# One line each, parts between tabs: @phase id title | @p percent detail | @n checked bad suspicious | @item kind title
# text id | @done kind title text. Kinds: ok, warn, bad, info. A percent below 0: nobody knows how long.
$script:ProtectProgress = $false
function Write-ProtectLine {
    param([string[]]$Parts)
    if (-not $script:ProtectProgress) { return }
    [Console]::Out.WriteLine('@' + ((@($Parts) | ForEach-Object { ([string]$_) -replace '[\t\r\n]+', ' ' }) -join "`t"))
    [Console]::Out.Flush()
}
function Write-ProtectPhase { param([string]$Id, [string]$Title) Write-ProtectLine 'phase', $Id, $Title }
function Write-ProtectProgress { param([int]$Percent, [string]$Detail) Write-ProtectLine 'p', "$Percent", $Detail }
function Write-ProtectItem { param([string]$Kind, [string]$Title, [string]$Text = '', [string]$Id = '') Write-ProtectLine 'item', $Kind, $Title, $Text, $Id }
function Write-ProtectDone { param([string]$Kind, [string]$Title, [string]$Text = '') Write-ProtectLine 'done', $Kind, $Title, $Text }

function Write-ProtectLog {
    param([string]$Message, [string]$File = $ProtectLog)
    New-Item -ItemType Directory -Force (Split-Path -Parent $File) | Out-Null
    Add-Content -LiteralPath $File -Value ('{0} {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8
    $lines = @(Get-Content -LiteralPath $File -ErrorAction SilentlyContinue)
    if ($lines.Count -gt 2000) { $lines | Select-Object -Last 1500 | Set-Content -LiteralPath $File -Encoding UTF8 }
}

# ---------------------------------------------------------------- signatures
# A rules file -> @{ Version; Published; Signatures = @{ SHA256 = name }; Yara }. Throws on anything malformed, so a bad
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
    $yara = @()
    if ($o.yara) { $yara = ConvertFrom-YaraRules (@($o.yara) -join "`n") }
    return [pscustomobject]@{ Version = [version][string]$o.version; Published = [string]$o.published; Signatures = $sigs; Yara = $yara }
}

# The newest valid list among the downloaded ones (only with a right signature) and the one that came with JanOS.
function Get-ProtectRules {
    $best = $null
    $key = Get-ProtectPublicKey
    if ($key) { foreach ($f in $ProtectRulesFile, $ProtectPreviousFile) { $r = Read-SignedRules $f $key; if ($r -and (-not $best -or $r.Version -gt $best.Version)) { $best = $r } } }
    foreach ($f in @((Join-Path $PackageDir 'rules\protect-rules.json'), (Join-Path $AppDir 'rules\protect-rules.json'))) {
        if (-not (Test-Path -LiteralPath $f)) { continue }
        try { $r = ConvertFrom-ProtectRules ([IO.File]::ReadAllText($f)) } catch { continue }
        if (-not $best -or $r.Version -gt $best.Version) { $best = $r }
    }
    if (-not $best) { $best = [pscustomobject]@{ Version = [version]'0.0'; Published = ''; Signatures = @{}; Yara = @() } }
    return $best
}

# documents and pictures: never a program, whatever their name says
$PaperExtensions = @('.pdf', '.doc', '.docx', '.xls', '.xlsx', '.ppt', '.pptx', '.txt', '.rtf', '.jpg', '.jpeg', '.png', '.gif', '.mp3', '.mp4', '.mov')
function Test-PaperFile {
    param([string]$Path)
    return ($PaperExtensions -contains [IO.Path]::GetExtension($Path).ToLower())
}

function Test-RiskyFile {
    param([string]$Path)
    return ($RiskyExtensions -contains [IO.Path]::GetExtension($Path).ToLower())
}

# The SHA-256 of files the user trusts.
function Get-ProtectAllowed {
    return @(Get-Content -LiteralPath $ProtectAllowFile -ErrorAction SilentlyContinue | Where-Object { $_ -match '^[0-9A-Fa-f]{64}' } | ForEach-Object { $_.Substring(0, 64).ToUpper() })
}

# ---------------------------------------------------------------- behavior: what looks wrong, before anyone knows it
function Get-SuspiciousReason {
    param([string]$Path, [string[]]$StartupDir = @())
    $name = [IO.Path]::GetFileName($Path)
    if ($name.IndexOf([char]0x202E) -ge 0) { return 'its name hides a reversed character, to look like another file type' }
    if ($name -match '\.(pdf|docx?|xlsx?|pptx?|txt|rtf|jpe?g|png|gif|mp3|mp4|mov|zip)\s*\.(exe|scr|com|pif|bat|cmd|js|jse|vbs|vbe|hta|wsf|ps1|lnk)$') { return 'a program named like a document or picture' }
    foreach ($d in $StartupDir) { if ($d -and $Path.StartsWith($d.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -and (Test-RiskyFile $Path)) { return 'a new program set to start when you sign in' } }
    return $null
}

function Move-ToRecycleBin {
    param([string]$Path)
    Add-Type -AssemblyName Microsoft.VisualBasic
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($Path, [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs, [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
}

# A bad file goes to the quarantine; only if that fails, to the Recycle Bin. -> where it went
function Move-BadFile {
    param([string]$Path, [string]$Reason)
    try { [void](Add-ProtectQuarantine $Path $Reason); return 'the quarantine' }
    catch { Write-ProtectLog "quarantine: $($_.Exception.Message)" }
    Move-ToRecycleBin $Path
    Write-ProtectAudit 'recycled' $Path '' $Reason
    return 'the Recycle Bin'
}

# One file: known malware -> the quarantine and a notice; suspicious -> a notice and a line in suspicious.log.
# -> blocked, found, suspicious, clean, unsigned (clean, from the internet, signed by nobody) or gone
function Invoke-ProtectFile {
    param([string]$Path, $Rules, [string[]]$StartupDir = @(), [hashtable]$Warned = @{}, [string[]]$Allowed = $null, [switch]$Outside, [string]$Scanner = '')
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return 'gone' }
    $v = Get-ProtectVerdict $Path $Rules $StartupDir $Allowed -Outside:$Outside -Scanner $Scanner
    $file = [IO.Path]::GetFileName($Path)
    if ($v.Kind -eq 'malware') {
        if ($script:DryRunMode) { Write-ProtectItem 'bad' $file "$($v.Why) (dry run: not moved)"; Write-Host "  would move: $($v.Why) : $Path"; return 'found' }
        try {
            $where = Move-BadFile $Path $v.Why
            Write-ProtectLog "BLOCKED $($v.Why) : $Path (moved to $where)"
            Write-ProtectItem 'bad' $file "$($v.Why), moved to $where"
            [void](Show-JanOSToast 'JanOS Protect blocked a file' "`"$file`" is known malware ($($v.Why)). It was moved to $where, where it cannot do anything.")
            return 'blocked'
        } catch {
            Write-ProtectLog "FOUND $($v.Why) : $Path (could not move it: $($_.Exception.Message))"
            Write-ProtectAudit 'found, not moved' $Path $v.Sha256 $v.Why
            Write-ProtectItem 'bad' $file "$($v.Why); it could not be moved, delete it yourself"
            [void](Show-JanOSToast 'JanOS Protect found malware' "`"$file`" is known malware ($($v.Why)). It could not be moved; delete it yourself.")
            return 'found'
        }
    }
    if ($v.Kind -eq 'suspicious') {
        Write-ProtectItem 'warn' $file $v.Why
        if ($script:DryRunMode) { Write-Host "  suspicious: $($v.Why) : $Path"; return 'suspicious' }
        if (-not $Warned.ContainsKey($Path)) {
            $Warned[$Path] = $true
            Write-ProtectLog ("{0} {1} : {2}" -f $v.Sha256, $v.Why, $Path) $ProtectSuspectLog
            Write-ProtectLog "SUSPICIOUS $($v.Why) : $Path"
            Write-ProtectAudit 'warned' $Path $v.Sha256 $v.Why
            [void](Show-JanOSToast 'JanOS Protect: be careful' "`"$file`" looks suspicious: $($v.Why). Do not open it unless you know where it came from.")
        }
        return 'suspicious'
    }
    if ($v.Trust -eq 'unsigned') { return 'unsigned' }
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

# ---------------------------------------------------------------- the shield: runs at sign-in, as long as you are signed in
# The same protection as the native shield (src\JanOSProtect.cs), as an open script: used where the native one cannot be
# built, or where Windows does not let it run. It sleeps until Windows says that something changed (files, sign-in
# programs, drives). The parameters replace the usual places, for the tests.
function Get-SignInPlaces {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $run = 'Software\Microsoft\Windows\CurrentVersion\Run'
    @{ Who = 'you'; Hive = 'HKEY_USERS'; Key = "$sid\$run" }
    @{ Who = 'all users'; Hive = 'HKEY_LOCAL_MACHINE'; Key = $run }
    if ([Environment]::Is64BitOperatingSystem) { @{ Who = 'all users, 32-bit'; Hive = 'HKEY_LOCAL_MACHINE'; Key = 'Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run' } }
}

# The program of a command, without the numbers of its version: an update of a known app is not news. The same as
# Program() in src\JanOSProtect.cs, because both read and write signin.txt.
function Get-SignInProgram {
    param([string]$Command)
    $m = [regex]::Match($Command, '^\s*"([^"]+)"|^\s*(.+?\.(?:exe|cmd|bat|vbs|js|ps1|com|scr))(?=\s|$)', 'IgnoreCase')
    $p = $(if (-not $m.Success) { $Command } elseif ($m.Groups[1].Success) { $m.Groups[1].Value } else { $m.Groups[2].Value })
    # a program that runs other things: what it is told to run counts
    if (($p -split '[\\/]')[-1] -match '^(cmd|powershell|pwsh|wscript|cscript|mshta|rundll32|regsvr32|explorer)(\.exe)?$') { $p = $Command }
    return ($p.ToLowerInvariant() -replace '\d+', '#' -replace '[\r\n]', ' ')
}

# Says what is set to start at sign-in since last time, also when it came while the shield was not running.
function Test-SignInPrograms {
    param([object[]]$Places)
    $file = Join-Path $ProtectDir 'signin.txt'
    $had = Test-Path -LiteralPath $file
    $known = New-Object Collections.Generic.HashSet[string]
    if ($had) { foreach ($l in [IO.File]::ReadAllLines($file)) { [void]$known.Add($l) } }
    $add = @()
    foreach ($place in $Places) {
        $k = Get-Item -LiteralPath "Registry::$($place.Hive)\$($place.Key)" -ErrorAction SilentlyContinue
        if (-not $k) { continue }
        foreach ($n in $k.GetValueNames()) {
            $v = [string]$k.GetValue($n)
            $id = Get-SignInProgram $v
            if (-not $id -or -not $known.Add($id)) { continue }
            $add += $id
            if (-not $had) { continue }                 # the first time: what is there already
            Write-ProtectLog "SUSPICIOUS new sign-in program '$n' ($($place.Who)) : $v"
            Write-ProtectLog "- new sign-in program (Run key) '$n' : $v" $ProtectSuspectLog
            Write-ProtectAudit 'warned' '' '' "new sign-in program '$n' : $v"
            [void](Show-JanOSToast 'JanOS Protect: new sign-in program' "`"$n`" was set to start when you sign in. If you did not install something just now, check it in Task Manager > Startup apps.")
        }
        $k.Close()
    }
    if (-not $had -or $add.Count) { [IO.File]::AppendAllText($file, (($add | ForEach-Object { "$_`r`n" }) -join ''), (New-Object Text.UTF8Encoding $false)) }
}

# The hosts file: "name > address" for every web address in it. Names inside a home or a developer's PC are nobody's trick.
function Get-HostsLines {
    param([string]$File)
    foreach ($l in [IO.File]::ReadAllLines($File)) {
        $q = @(($l -split '#')[0] -split '\s+' | Where-Object { $_ })
        for ($i = 1; $i -lt $q.Count; $i++) { if ($q[$i].Contains('.') -and $q[$i] -notmatch '\.(local|localhost|internal|test|lan|home|arpa)$') { "$($q[$i]) > $($q[0])" } }
    }
}

# A drive that was plugged in: its programs, to be checked, and whether it wants to start one by itself.
function Get-DriveFiles {
    param([string]$Root, [hashtable]$Warned)
    $info = New-Object IO.DriveInfo $Root
    for ($i = 0; $i -lt 20 -and -not $info.IsReady; $i++) { Start-Sleep -Milliseconds 500 }
    if (-not $info.IsReady -or @('CDRom', 'Network') -contains [string]$info.DriveType) { return }
    $n = 0
    $files = @(Get-ChildItem -LiteralPath $Root -File -Recurse -Depth 3 -Force -ErrorAction SilentlyContinue | Where-Object { (Test-RiskyFile $_.FullName) -or (Test-PaperFile $_.FullName) } |
            Where-Object { $n -lt 300 } | ForEach-Object { if (Test-RiskyFile $_.FullName) { $n++ }; $_.FullName })
    Write-ProtectLog "drive $Root plugged in: $n programs to check$(if ($n -ge 300) { ' (the first ones)' })"
    $auto = Join-Path $Root 'autorun.inf'
    if ([string]$info.DriveType -eq 'Removable' -and (Test-Path -LiteralPath $auto) -and -not $Warned.ContainsKey($auto) -and
        [regex]::IsMatch([IO.File]::ReadAllText($auto), '^\s*(open|shellexecute|shell\\[^=]*command)\s*=', 'IgnoreCase, Multiline')) {
        $Warned[$auto] = $true
        Write-ProtectLog "- a drive that wants to start a program by itself : $auto" $ProtectSuspectLog
        Write-ProtectLog "SUSPICIOUS a drive that wants to start a program by itself : $auto"
        Write-ProtectAudit 'warned' $auto '' 'a drive that wants to start a program by itself'
        [void](Show-JanOSToast 'JanOS Protect: be careful' "The drive $Root wants to start a program by itself. Open only files you know on it.")
    }
    return $files
}

function Invoke-ProtectWatch {
    param([string[]]$Folders = @(Get-ProtectFolders), [object[]]$Places = @(Get-SignInPlaces), [string]$HostsFile = (Join-Path ([Environment]::SystemDirectory) 'drivers\etc\hosts'),
        [string]$Scanner = (Get-MpCmdRun), [string]$Name = 'JanOSProtect', [int]$Longest = 3600)
    # one shield for each user, native or not; JanOS Settings sees by this name that it runs
    $first = $false
    $single = New-Object Threading.Mutex $true, "Local\$Name", ([ref]$first)
    if (-not $first) { $single.Dispose(); return }
    try { [Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal' } catch { Write-Verbose 'priority not changed' }
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    $rules = Get-ProtectRules
    $allowed = @(Get-ProtectAllowed)
    $startup = @([Environment]::GetFolderPath('Startup'), [Environment]::GetFolderPath('CommonStartup') | Where-Object { $_ })
    # a warning is given once for a file, also after a restart
    $warned = @{}
    foreach ($l in @(Get-Content -LiteralPath $ProtectSuspectLog -Encoding UTF8 -ErrorAction SilentlyContinue)) { $i = $l.LastIndexOf(' : '); if ($i -gt 0) { $warned[$l.Substring($i + 3)] = $true } }
    $watchers = @()
    $listen = {
        param([string]$Folder, [string]$Filter, [string]$What, [bool]$Deep)
        $w = New-Object IO.FileSystemWatcher $Folder, $Filter
        $w.IncludeSubdirectories = $Deep
        $w.NotifyFilter = [IO.NotifyFilters]'FileName, LastWrite, Size'
        $w.InternalBufferSize = 32768
        foreach ($ev in 'Created', 'Changed', 'Renamed', 'Error') { Register-ObjectEvent -InputObject $w -EventName $ev -SourceIdentifier "$Name.$What.$([Guid]::NewGuid().ToString('N')).$ev" | Out-Null }
        $w.EnableRaisingEvents = $true
        $w
    }
    foreach ($dir in $Folders) { $watchers += & $listen $dir '*' 'file' ($dir -ne [Environment]::GetFolderPath('Desktop')) }
    foreach ($f in 'rules.json', 'allowed.txt') { $watchers += & $listen $ProtectDir $f 'list' $false }
    $hostsBefore = $null
    if ($HostsFile -and (Test-Path -LiteralPath $HostsFile)) {
        try { $hostsBefore = @(Get-HostsLines $HostsFile); $watchers += & $listen ([IO.Path]::GetDirectoryName($HostsFile)) ([IO.Path]::GetFileName($HostsFile)) 'hosts' $false }
        catch { Write-ProtectLog "the hosts file is not watched: $($_.Exception.Message)" }
    }
    $heard = $true
    foreach ($p in $Places) {
        $q = "SELECT * FROM RegistryKeyChangeEvent WHERE Hive='$($p.Hive)' AND KeyPath='$($p.Key.Replace('\', '\\'))'"
        try { Register-WmiEvent -Namespace 'root\default' -Query $q -SourceIdentifier "$Name.signin.$([Guid]::NewGuid().ToString('N'))" -ErrorAction Stop } catch { $heard = $false }
    }
    if (-not $heard) { Write-ProtectLog 'Windows does not tell about every sign-in program; JanOS Protect looks once an hour' }
    try { Register-WmiEvent -Query 'SELECT * FROM Win32_VolumeChangeEvent' -SourceIdentifier "$Name.drive" -ErrorAction Stop } catch { Write-ProtectLog "drives are not watched: $($_.Exception.Message)" }
    $pending = @{}
    $drives = @{}
    $lastDay = (Get-Date).Date
    Write-ProtectLog "watch started (script); signatures: $($rules.Signatures.Count) known files, $($rules.Yara.Count) rules"
    $dirty = @{ signin = $true; list = $false; hosts = $false }
    try {
        while ($true) {
            # nothing to do: sleep until Windows says something (an hour at most, for the daily update)
            if (-not ($dirty.signin -or $dirty.list -or $dirty.hosts)) {
                $got = Wait-Event -Timeout $(if ($pending.Count) { 1 } else { $Longest })
                if (-not $got -and -not $pending.Count -and -not $heard) { $dirty.signin = $true }
            }
            foreach ($e in @(Get-Event)) {
                Remove-Event -EventIdentifier $e.EventIdentifier -ErrorAction SilentlyContinue
                $kind = ($e.SourceIdentifier -split '\.')[1]
                if ($e.SourceIdentifier -like '*.Error') { Write-ProtectLog "too many changes at once in $($e.Sender.Path); the daily scan looks at the rest"; continue }
                if ($kind -eq 'file') {
                    $path = [string]$e.SourceEventArgs.FullPath
                    if ($path -and ((Test-RiskyFile $path) -or (Test-PaperFile $path) -or (Get-SuspiciousReason $path $startup))) { $pending[$path] = Get-Date }
                }
                elseif ($kind -eq 'drive') {
                    $v = $e.SourceEventArgs.NewEvent
                    $root = "$($v.DriveName)\"
                    if ($root -notmatch '^[A-Za-z]:\\$') { continue }
                    if ($v.EventType -eq 3) { $drives.Remove($root) }
                    elseif ($v.EventType -eq 2 -and -not $drives.ContainsKey($root)) {
                        $drives[$root] = $true
                        try { foreach ($f in @(Get-DriveFiles $root $warned)) { $pending[$f] = Get-Date } } catch { Write-ProtectLog "drive ${root} : $($_.Exception.Message)" }
                    }
                }
                elseif ($dirty.ContainsKey($kind)) { $dirty[$kind] = $true }
            }
            # a file is checked once nobody has written to it for 2 seconds (downloads arrive in pieces)
            foreach ($p in @($pending.Keys)) {
                if (((Get-Date) - $pending[$p]).TotalSeconds -lt 2) { continue }
                $pending.Remove($p)
                $out = [bool]$drives[[IO.Path]::GetPathRoot($p)]
                try { [void](Invoke-ProtectFile $p $rules $startup $warned $allowed -Outside:$out -Scanner $Scanner) } catch { Write-ProtectLog "error on $p : $($_.Exception.Message)" }
            }
            if ($dirty.list -or $dirty.hosts -or $dirty.signin) { Start-Sleep -Milliseconds 300 }      # let the writer finish
            if ($dirty.list) {
                $dirty.list = $false
                $rules = Get-ProtectRules
                $allowed = @(Get-ProtectAllowed)
                Write-ProtectLog "signatures loaded again: $($rules.Signatures.Count) known files, $($allowed.Count) allowed"
            }
            if ($dirty.signin) { $dirty.signin = $false; try { Test-SignInPrograms $Places } catch { Write-ProtectLog "sign-in programs: $($_.Exception.Message)" } }
            if ($dirty.hosts) {
                $now = $null
                try { $now = @(Get-HostsLines $HostsFile) } catch { continue }          # being written: again in a moment
                $dirty.hosts = $false
                $new = @($now | Where-Object { $hostsBefore -notcontains $_ })
                $hostsBefore = $now
                if ($new.Count) {
                    $some = (@($new | Select-Object -First 3) -join ', ') + $(if ($new.Count -gt 3) { " and $($new.Count - 3) more" })
                    Write-ProtectLog "SUSPICIOUS the hosts file changed : $some"
                    Write-ProtectLog "- the hosts file changed : $some" $ProtectSuspectLog
                    Write-ProtectAudit 'warned' $HostsFile '' "the hosts file changed : $some"
                    [void](Show-JanOSToast 'JanOS Protect: web addresses changed' "A program changed where these lead: $some. If it was not you or an ad blocker of yours, scan this PC.")
                }
            }
            if ((Get-Date).Date -ne $lastDay) { $lastDay = (Get-Date).Date; Write-ProtectLog (Update-ProtectRules) }
        }
    } finally {
        Get-EventSubscriber | Where-Object { $_.SourceIdentifier -like "$Name.*" } | Unregister-Event -ErrorAction SilentlyContinue
        foreach ($w in $watchers) { $w.Dispose() }
        $single.ReleaseMutex(); $single.Dispose()
    }
}

# ---------------------------------------------------------------- the native shield
# Builds JanOSProtect.exe when it is missing or its source changed. Returns $true when it is ready.
# Not again once Windows refused to run this very version (see Start-ProtectShield).
function Build-ProtectWatcher {
    if (Test-ProtectRefused) { return $false }
    Build-JanOSProgram 'JanOSProtect' -References @('Microsoft.VisualBasic.dll', 'System.IO.Compression.dll') -BeforeReplace { Stop-ProtectWatch }
}

# Windows can refuse a new program that nobody signed, for example Defender's rule "Use advanced protection against
# ransomware". That is Windows' decision: JanOS does not ask it to look away. It notes which version was refused, does
# not try that one again (each try would show a notice), and runs the shield as an open script instead.
$ProtectRefusedFile = "$ProtectExe.refused"
function Get-ProtectSourceHash { (Get-FileHash -LiteralPath (Join-Path $SrcDir 'JanOSProtect.cs') -Algorithm SHA256).Hash }
function Test-ProtectRefused { return ((Test-Path -LiteralPath $ProtectRefusedFile) -and ([string](Get-Content -LiteralPath $ProtectRefusedFile -TotalCount 1)).Trim() -eq (Get-ProtectSourceHash)) }
function Set-ProtectRefused {
    Set-Content -LiteralPath $ProtectRefusedFile -Value (Get-ProtectSourceHash) -Encoding ASCII
    Remove-Item -LiteralPath $ProtectExe, "$ProtectExe.source" -Force -ErrorAction SilentlyContinue
}

# the downloaded list counts only with a right signature, so the native shield gets the key as well
function Get-ProtectArguments {
    '"{0}"' -f $ProtectDir
    $key = Get-ProtectKeyFile
    if ($key) { '-key'; '"{0}"' -f $key; '-signed'; '"{0}"' -f $ProtectRulesFile }
    foreach ($d in $PackageDir, $AppDir) { '"{0}"' -f (Join-Path $d 'rules\protect-rules.json') }
}

# janos protect start (the sign-in task): signatures updated, then the native shield started, or the PowerShell one.
function Start-ProtectShield {
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    Write-ProtectLog (Update-ProtectRules)
    if (Build-ProtectWatcher) {
        $argList = @(Get-ProtectArguments) + @('-janos', ('"{0}"' -f (Get-JanOSScript)))
        $i = New-Object Diagnostics.ProcessStartInfo $ProtectExe, ($argList -join ' ')
        $i.UseShellExecute = $true; $i.WindowStyle = 'Hidden'
        try { [Diagnostics.Process]::Start($i).Dispose(); return 0 }
        catch {
            $why = $_.Exception.GetBaseException()
            # access denied, called unwanted, or forbidden by a rule: that is an answer, not an accident
            if ($why -is [ComponentModel.Win32Exception] -and @(5, 225, 226, 577, 1260, 4551) -contains $why.NativeErrorCode) { Set-ProtectRefused }
            Write-ProtectLog "Windows did not let the native shield start ($($why.Message)); the same shield runs as a script instead"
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

# Microsoft Defender's scanner for one file. -> the name of what it found, or $null. It only looks (-DisableRemediation).
function Invoke-DefenderFileScan {
    param([string]$Path, [string]$Scanner = (Get-MpCmdRun))
    if (-not $Scanner -or -not (Test-Path -LiteralPath $Scanner)) { return $null }
    $i = New-Object Diagnostics.ProcessStartInfo $Scanner, ('-Scan -ScanType 3 -File "{0}" -DisableRemediation' -f $Path)
    $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true
    $p = [Diagnostics.Process]::Start($i)
    try {
        $text = $p.StandardOutput.ReadToEndAsync()
        if (-not $p.WaitForExit(120000)) { $p.Kill(); return $null }
        if ($p.ExitCode -eq 0) { return $null }
        if ($text.Result -match '(?m)^\s*Threat\s*:\s*(\S.*?)\s*$') { return $Matches[1] }
        throw "Microsoft Defender's scanner did not answer (code $($p.ExitCode)); another antivirus may be in charge"
    } finally { $p.Dispose() }
}

# Microsoft Defender's quick scan. -> @{ Kind; Text }
function Invoke-DefenderQuickScan {
    param([switch]$Update)
    $def = Get-DefenderStatus
    $mp = Get-MpCmdRun
    if (-not $def -or -not $def.On -or -not $mp) { return @{ Kind = 'warn'; Text = 'Microsoft Defender is off (another antivirus may be in charge)' } }
    if ($script:DryRunMode) { return @{ Kind = 'ok'; Text = 'not run (dry run)' } }
    if ($Update) { Write-ProtectProgress -1 "Updating Defender's signatures"; & $mp -SignatureUpdate | Out-Null }
    Write-ProtectProgress -1 'Looking at memory, start-up places and system folders'
    & $mp -Scan -ScanType 1 | Out-Null
    $code = $LASTEXITCODE
    switch ($code) {
        0 { return @{ Kind = 'ok'; Text = 'no threats' } }
        2 { return @{ Kind = 'bad'; Text = 'threats found and handled by Microsoft Defender (see Windows Security > Protection history)' } }
        default { return @{ Kind = 'warn'; Text = "ended with code $code" } }
    }
}

function Save-ProtectScanTime {
    if ($script:DryRunMode) { return }
    $state = Read-State $UserStateFile
    $state['ProtectLastScan'] = (Get-Date).ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    Save-State $state $UserStateFile
}

function Invoke-ProtectScan {
    param([switch]$Quiet)
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    Write-ProtectPhase 'files' 'Checking your files'
    Write-ProtectProgress 0 'Reading the list of known bad files'
    $msg = Update-ProtectRules
    Write-ProtectLog "remediator: $msg"
    if (-not $Quiet) { Write-Host "  $msg" }
    $rules = Get-ProtectRules
    $startup = [Environment]::GetFolderPath('Startup')
    $allowed = @(Get-ProtectAllowed)
    $n = @{ checked = 0; blocked = 0; suspicious = 0; unsigned = 0 }
    $files = New-Object Collections.Generic.List[string]
    foreach ($dir in Get-ProtectFolders) {
        $deep = $dir -ne [Environment]::GetFolderPath('Desktop')
        Get-ChildItem -LiteralPath $dir -File -Recurse:$deep -Force -ErrorAction SilentlyContinue | ForEach-Object {
            if ((Test-RiskyFile $_.FullName) -or (Test-PaperFile $_.FullName) -or (Get-SuspiciousReason $_.FullName)) { $files.Add($_.FullName) }
        }
    }
    # a program already in the Startup folder is not news: only the shield warns about new ones there
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $done = 0
    foreach ($f in $files) {
        switch (Invoke-ProtectFile $f $rules @() @{} $allowed) { 'blocked' { $n.blocked++ } 'found' { $n.blocked++ } 'suspicious' { $n.suspicious++ } 'unsigned' { $n.unsigned++ } }
        $done++
        if (-not (Test-PaperFile $f)) { $n.checked++ }
        if ($clock.ElapsedMilliseconds -ge 80 -or $done -eq $files.Count) {
            $clock.Restart()
            Write-ProtectProgress ([int](100 * $done / $files.Count)) ([IO.Path]::GetFileName($f))
            Write-ProtectLine 'n', "$($n.checked)", "$($n.blocked)", "$($n.suspicious)"
        }
    }
    $line = "checked $($n.checked) programs in your folders: $($n.blocked) known malware, $($n.suspicious) suspicious"
    if ($n.unsigned) { $line += ", $($n.unsigned) from the internet without a signature" }
    Write-ProtectLog "remediator: $line"
    if (-not $Quiet) { Write-Host "  $line" }
    Write-ProtectItem $(if ($n.blocked) { 'bad' } elseif ($n.suspicious) { 'warn' } else { 'ok' }) 'Your files' ($line -replace '^checked', 'Checked')
    Write-ProtectPhase 'defender' 'Microsoft Defender quick scan'
    if (-not $Quiet) { Write-Host '  Microsoft Defender quick scan...' }
    $d = Invoke-DefenderQuickScan -Update
    Write-ProtectLog "remediator: Defender quick scan: $($d.Text)"
    if (-not $Quiet) { Write-Host "  Defender quick scan: $($d.Text)" }
    Write-ProtectItem $d.Kind 'Microsoft Defender' ($d.Text.Substring(0, 1).ToUpper() + $d.Text.Substring(1))
    if ($d.Kind -eq 'bad') { [void](Show-JanOSToast 'JanOS Protect' 'Microsoft Defender found and handled threats. See Windows Security > Protection history.') }
    Save-ProtectScanTime
    if (-not $script:DryRunMode) { Write-ProtectAudit 'scan' '' '' "$line; Defender: $($d.Text)" }
    if ($n.blocked -or $d.Kind -eq 'bad') { Write-ProtectDone 'bad' 'Threats were found' "$($n.blocked) moved to the quarantine or named below" }
    elseif ($n.suspicious) { Write-ProtectDone 'warn' 'Look at these files' 'Nothing known to be bad, but something looks unusual' }
    else { Write-ProtectDone 'ok' 'No threats found' "$($n.checked) programs checked" }
    return 0
}

# janos protect defender: only Microsoft Defender's quick scan
function Invoke-ProtectDefender {
    Write-ProtectPhase 'defender' 'Windows Security quick scan'
    Write-Host '  Microsoft Defender quick scan...'
    $d = Invoke-DefenderQuickScan
    Write-ProtectLog "Defender quick scan: $($d.Text)"
    Write-Host "  Defender quick scan: $($d.Text)"
    $def = Get-DefenderStatus
    if ($def) {
        Write-ProtectItem $(if ($def.RealTime) { 'ok' } else { 'bad' }) 'Real-time protection' $(if ($def.RealTime) { 'On' } else { 'Off. Turn it on in Windows Security' })
        if ($def.Signatures) { Write-ProtectItem 'ok' 'Virus definitions' ('From {0:yyyy-MM-dd}' -f $def.Signatures) }
    }
    if (-not $script:DryRunMode) { Write-ProtectAudit 'scan' '' '' "Defender: $($d.Text)" }
    Write-ProtectDone $d.Kind $(switch ($d.Kind) { 'ok' { 'No threats found' } 'bad' { 'Threats were found' } default { 'The scan did not finish' } }) ($d.Text.Substring(0, 1).ToUpper() + $d.Text.Substring(1))
    return $(if ($d.Kind -eq 'warn') { 1 } else { 0 })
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

# After an update the shield that runs is the old one. Its task must have ended before it can start again.
function Restart-ProtectShield {
    Stop-ProtectWatch
    for ($i = 0; $i -lt 25 -and [string](Get-ScheduledTask -TaskName $ProtectTasks.Watch -ErrorAction SilentlyContinue).State -eq 'Running'; $i++) { Start-Sleep -Milliseconds 200 }
    Start-ScheduledTask -TaskName $ProtectTasks.Watch
}

function Set-Protect {
    param([bool]$On)
    $state = Read-State $UserStateFile
    if ($On) {
        Invoke-Change "turn on JanOS Protect (tasks `"$($ProtectTasks.Watch)`" at sign-in and `"$($ProtectTasks.Scan)`" when the PC is idle)" {
            Register-JanOSTask $ProtectTasks.Watch 'protect start' @(New-LogonTrigger 'PT30S') 'JanOS Protect: takes known malware out of Downloads, Desktop and Startup and warns about suspicious programs.' -NoTimeLimit
            Register-JanOSTask $ProtectTasks.Scan 'protect scan -Quiet' @(New-ScheduledTaskTrigger -Daily -At '13:00') 'JanOS Protect Remediator: when the PC is awake and idle, updates the signatures, checks your folders and runs a Microsoft Defender quick scan.' -WhenIdle
            $state['Protect'] = $true
            Save-State $state $UserStateFile
            if (-not $state['ProtectMonthlyOff']) { [void](Set-ProtectMonthly $true) }
            Restart-ProtectShield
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
            Remove-Item -LiteralPath $ProtectRefusedFile -Force -ErrorAction SilentlyContinue      # turned on again: Windows is asked again
            $state.Remove('Protect') | Out-Null
            Save-State $state $UserStateFile
        }
    }
    return 0
}

# Tries every part with harmless files: the rules, the archives, the quarantine, and the shield itself in Downloads.
function Invoke-ProtectTest {
    $bad = 0
    $say = {
        param([bool]$Ok, [string]$Title, [string]$Good, [string]$Wrong)
        Write-ProtectItem $(if ($Ok) { 'ok' } else { 'bad' }) $Title $(if ($Ok) { $Good } else { $Wrong })
        Write-Host "  ${Title}: $(if ($Ok) { $Good } else { $Wrong })" -ForegroundColor $(if ($Ok) { 'Green' } else { 'Yellow' })
    }
    $rules = Get-ProtectRules
    Write-ProtectPhase 'rules' 'Trying the rules'
    Write-ProtectProgress 10 'With a harmless sample'
    $sample = [Text.Encoding]::ASCII.GetBytes((@('JANOS', 'PROTECT', 'SYNTHETIC', 'SAMPLE', '1') -join '-'))
    $ok = (Get-BytesVerdict $sample 'sample.cmd' $rules).Kind -eq 'malware' -and (Test-ProtectRulesWork $rules)
    if (-not $ok) { $bad++ }
    & $say $ok 'Rules' "Version $($rules.Version) finds its sample" 'The sample was not found'
    Write-ProtectPhase 'vault' 'Trying the quarantine'
    Write-ProtectProgress 35 'A harmless file goes in and is deleted'
    $f = Join-Path $ProtectDir 'JanOS-Protect-quarantine-test.txt'
    $ok = $false
    try {
        New-Item -ItemType Directory -Force $ProtectDir | Out-Null
        [IO.File]::WriteAllText($f, 'JanOS Protect: a harmless file to try the quarantine.')
        $id = Add-ProtectQuarantine $f 'JanOS test'
        $ok = -not (Test-Path -LiteralPath $f) -and @(Get-ProtectQuarantine | Where-Object { $_.id -eq $id }).Count -eq 1
        Remove-ProtectQuarantine $id
    } catch { Write-ProtectLog "test: $($_.Exception.Message)" }
    Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue
    if (-not $ok) { $bad++ }
    & $say $ok 'Quarantine' 'A file went in, and nobody could open it by accident' 'The file could not be moved'
    Write-ProtectPhase 'shield' 'Trying the shield'
    Write-ProtectProgress 60 'A harmless test file in Downloads'
    $path = Join-Path @(Get-ProtectFolders)[0] $ProtectTestName
    [IO.File]::WriteAllText($path, $ProtectTestText, (New-Object Text.ASCIIEncoding))
    Write-Host "  Made a harmless test file: $path"
    $running = Test-ProtectWatchRunning
    if (-not $running) { $r = Invoke-ProtectFile $path $rules }
    else {
        for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $path); $i++) { Start-Sleep -Milliseconds 250; Write-ProtectProgress (60 + $i) 'Waiting for the shield to notice it' }
        $r = $(if (Test-Path -LiteralPath $path) { 'missed' } else { 'blocked' })
    }
    Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    # the test's own harmless file does not stay in the quarantine
    foreach ($q in @(Get-ProtectQuarantine | Where-Object { $_.name -eq $ProtectTestName -and $_.sha256 -eq (Get-TextSha256 $ProtectTestText) })) { try { Remove-ProtectQuarantine $q.id } catch { Write-ProtectLog "test: $($_.Exception.Message)" } }
    $ok = $r -eq 'blocked' -and $running
    if (-not $ok) { $bad++ }
    & $say $ok 'Shield' 'It caught the test file by itself' $(if (-not $running) { 'It is not running now; turn JanOS Protect on' } else { 'It did not see the test file. Run: janos doctor' })
    if ($bad) { Write-ProtectDone 'warn' 'Something did not work' 'See below' } else { Write-ProtectDone 'ok' 'Everything works' 'Only harmless test files were used' }
    return $(if ($bad) { 1 } else { 0 })
}

# One file, now: JanOS's own checks and Microsoft Defender's scanner. Nothing is moved.
function Invoke-ProtectCheck {
    param([string]$Path)
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { Write-Host 'Use: janos protect check "C:\path\to\file"'; return 1 }
    $full = (Get-Item -LiteralPath $Path -Force).FullName
    $v = Get-ProtectVerdict $full (Get-ProtectRules)
    $t = Get-ProtectTrust $full
    switch ($t.Level) {
        'trusted' { Write-Host "  Signed by $($t.Signer)." }
        'unsigned' { Write-Host '  Nobody signed this program.' }
        'broken' { Write-Host '  Its signature is broken: the file was changed.' -ForegroundColor Yellow }
        'untrusted' { Write-Host "  Signed by $($t.Signer), whom Windows does not know." -ForegroundColor Yellow }
    }
    if ($t.FromInternet) { Write-Host '  It came from the internet.' }
    if ($v.Kind -ne 'clean' -and $v.Kind -ne 'skipped') { $q = @($v.Kind, $v.Why) }
    else {
        $def = Get-DefenderStatus
        if (-not $def -or -not $def.On) { $q = @('clean-janos') }
        else { try { $hit = Invoke-DefenderFileScan $full; $q = @('clean'); if ($hit) { $q = @('malware', "$hit, Microsoft Defender") } } catch { $q = @('clean-janos') } }
    }
    switch ($q[0]) {
        'clean' { Write-Host '  Nothing found. JanOS Protect and Microsoft Defender know nothing bad about this file.' -ForegroundColor Green; return 0 }
        'clean-janos' { Write-Host "  JanOS Protect's list and rules know nothing bad about this file. To ask Microsoft Defender too: right-click it > Scan with Microsoft Defender." -ForegroundColor Green; return 0 }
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

# janos protect update: JanOS's list and Microsoft Defender's signatures
function Invoke-ProtectUpdate {
    Write-ProtectPhase 'list' "JanOS Protect's list"
    $r = Invoke-ProtectRulesUpdate
    if (-not $script:DryRunMode) { Write-ProtectLog $r.Text }
    Write-Host "  $($r.Text)"
    $text = $r.Text -replace '^signatures: ', ''
    Write-ProtectItem $(switch ($r.State) { 'failed' { 'warn' } 'nokey' { 'info' } default { 'ok' } }) "JanOS Protect's list" ($text.Substring(0, 1).ToUpper() + $text.Substring(1))
    Write-ProtectPhase 'defender' "Microsoft Defender's signatures"
    Write-ProtectProgress -1 'Asking Microsoft for new signatures'
    if ($script:DryRunMode) { $d = @{ Ok = $true; Text = 'not updated (dry run)' } } else { $d = Update-DefenderSignatures }
    Write-Host "  $($d.Text)"
    Write-ProtectItem $(if ($d.Ok) { 'ok' } else { 'warn' }) 'Microsoft Defender' $d.Text
    $good = $d.Ok -and $r.State -ne 'failed'
    Write-ProtectDone $(if ($good) { 'ok' } else { 'warn' }) $(if ($good) { 'Signatures are up to date' } else { 'Not everything could be updated' }) $(if ($r.State -eq 'updated') { "JanOS's list is now $($r.Version)" } else { '' })
    return $(if ($good) { 0 } else { 1 })
}

# every part's state: @{ Name; Text; Good } (Good $null: neither good nor bad)
function Get-ProtectStatusRows {
    $state = Read-State $UserStateFile
    $rules = Get-ProtectRules
    $row = { param($Name, $Text, $Good) [pscustomobject]@{ Name = $Name; Text = [string]$Text; Good = $Good } }
    if ($state['Protect']) {
        $running = Test-ProtectWatchRunning
        $native = Get-Process JanOSProtect -ErrorAction SilentlyContinue | Select-Object -First 1
        $how = $(if (Test-ProtectRefused) { 'as a script: Windows does not run the small program on this PC' } else { 'as a script' })
        if ($native) { $how = 'native, {0:0.0} MB of memory' -f ($native.WorkingSet64 / 1MB) }
        & $row 'Shield' $(if ($running) { "on ($how)" } else { 'on, but not running now (starts at sign-in)' }) $running
    } else { & $row 'Shield' 'off (turn on: janos protect on)' $null }
    & $row 'Signatures' ("{0} ({1} known files, {2} rules{3})" -f $rules.Version, $rules.Signatures.Count, $rules.Yara.Count, $(if ($rules.Published) { ", $($rules.Published)" } else { '' })) $(if ($rules.Signatures.Count) { $true } else { $false })
    & $row 'Signed updates' $(if (Get-ProtectPublicKey) { 'on: only a list with a right signature is used' } else { 'waiting for a signing key; the list that came with JanOS is used' }) $(if (Get-ProtectPublicKey) { $true } else { $null })
    $task = Get-ScheduledTask -TaskName $ProtectTasks.Monthly -ErrorAction SilentlyContinue
    $next = $null
    if ($task) { $next = ($task | Get-ScheduledTaskInfo -ErrorAction SilentlyContinue).NextRunTime }
    & $row 'Monthly update' $(if ($next) { 'on, next on {0:yyyy-MM-dd}' -f $next } elseif ($task) { 'on' } else { 'off (janos protect schedule on)' }) $(if ($task) { $true } else { $null })
    & $row 'Last scan' $(if ($state['ProtectLastScan']) { "$($state['ProtectLastScan'])" } else { 'no scan yet (janos protect scan)' }) $null
    $def = Get-DefenderStatus
    if ($def) {
        & $row 'Defender' $(if ($def.RealTime) { 'real-time protection on' } else { 'real-time protection OFF' }) $def.RealTime
        & $row 'Behavior monitor' $(if ($def.Behavior) { 'on' } else { 'off' }) $def.Behavior
        if ($def.Signatures) { & $row 'Defender updates' ('signatures from {0:yyyy-MM-dd}' -f $def.Signatures) (((Get-Date) - $def.Signatures).TotalDays -lt 3) }
    } else { & $row 'Defender' 'not available (another antivirus may be in charge)' $null }
    $fw = @(Get-NetFirewallProfile -ErrorAction SilentlyContinue)
    if ($fw.Count) { $off = @($fw | Where-Object { [string]$_.Enabled -eq 'False' }); & $row 'Firewall' $(if ($off.Count) { "OFF for: $($off.Name -join ', ')" } else { 'on' }) (-not $off.Count) }
    & $row 'Quarantine' "$(@(Get-ProtectQuarantine).Count) file(s)" $null
    & $row 'Allowed by you' "$(@(Get-ProtectAllowed).Count) file(s)" $null
    $a = Test-ProtectAudit
    & $row 'Audit log' $(if ($a.Ok) { "$($a.Count) entries, complete" } else { "line $($a.BadLine) was changed or removed" }) $a.Ok
}

function Show-ProtectStatus {
    Write-ProtectPhase 'status' 'Checking every part'
    Write-ProtectProgress -1 'JanOS Protect, Microsoft Defender, the firewall'
    $rows = @(Get-ProtectStatusRows)
    Write-Host ''
    Write-Host '  JanOS Protect' -ForegroundColor White
    foreach ($r in $rows) {
        Write-Row $r.Name $r.Text $r.Good
        Write-ProtectItem $(if ($null -eq $r.Good) { 'info' } elseif ($r.Good) { 'ok' } else { 'warn' }) $r.Name ($r.Text.Substring(0, 1).ToUpper() + $r.Text.Substring(1))
    }
    Write-Host ''
    Write-Host "  Log: $ProtectLog" -ForegroundColor DarkGray
    Write-Host ''
    $wrong = @($rows | Where-Object { $null -ne $_.Good -and -not $_.Good })
    Write-ProtectDone $(if ($wrong.Count) { 'warn' } else { 'ok' }) $(if ($wrong.Count) { 'Something needs a look' } else { 'This PC is protected' }) $(if ($wrong.Count) { $wrong.Name -join ', ' } else { 'Every part is as it should be' })
}

# janos protect quarantine [<file> | restore <id> | delete <id>]
function Invoke-ProtectQuarantine {
    param([string]$What, [string]$Id)
    switch ($What) {
        '' {
            $l = @(Get-ProtectQuarantine)
            if (-not $l.Count) { Write-Host '  The quarantine is empty.' }
            foreach ($o in $l) { Write-Host "  $($o.id)  $($o.when)  $($o.name)  ($($o.reason))"; Write-Host "      from $($o.from)" -ForegroundColor DarkGray }
            return 0
        }
        'restore' { $o = Get-QuarantineItem $Id; Invoke-Change "put `"$($o.name)`" back and allow it" { $to = Restore-ProtectQuarantine $Id; Write-Host "  It is back: $to" }; return 0 }
        'delete' { $o = Get-QuarantineItem $Id; Invoke-Change "delete `"$($o.name)`" for good" { Remove-ProtectQuarantine $Id }; return 0 }
        default {
            if (-not (Test-Path -LiteralPath $What -PathType Leaf)) { Write-Host "  There is no such file: $What" -ForegroundColor Yellow; return 1 }
            Invoke-Change "move to the quarantine: $What" { [void](Add-ProtectQuarantine $What $(if ($Id) { $Id } else { 'moved by you' })) }
            return 0
        }
    }
}

# janos protect audit: the log, and whether it is complete
function Show-ProtectAudit {
    $a = Test-ProtectAudit
    Get-Content -LiteralPath $ProtectAudit -Tail 20 -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $($_.Substring(65))" }
    if ($a.Ok) { Write-Host "  $($a.Count) entries; none was changed or removed." -ForegroundColor Green; return 0 }
    Write-Host "  Line $($a.BadLine) of $ProtectAudit was changed, or one before it removed." -ForegroundColor Red
    return 1
}

# janos protect [status] | on | off | scan | defender | check <file> | allow <file> | quarantine | update | monthly |
# schedule on|off | feed | audit | test | watch (used by the task). -Progress: lines for JanOS Settings.
function Invoke-Protect {
    param([string]$Action, [string]$Value = '', [string]$Value2 = '', [switch]$Quiet, [switch]$Progress)
    $script:ProtectProgress = [bool]$Progress
    if ($Progress) { try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false } catch { Write-Verbose 'no console' } }
    switch ($Action.ToLower()) {
        '' { Show-ProtectStatus; return 0 }
        'status' { Show-ProtectStatus; return 0 }
        'on' { return (Set-Protect $true) }
        'off' { return (Set-Protect $false) }
        'scan' { return (Invoke-ProtectScan -Quiet:$Quiet) }
        'defender' { return (Invoke-ProtectDefender) }
        'update' { return (Invoke-ProtectUpdate) }
        'monthly' { return (Invoke-ProtectMonthly -Quiet:$Quiet) }
        'schedule' {
            switch ($Value.ToLower()) { 'on' { return (Set-ProtectMonthly $true) } 'off' { return (Set-ProtectMonthly $false) } default { Write-Host 'Use: janos protect schedule on   or   janos protect schedule off'; return 1 } }
        }
        'feed' { return (Set-ProtectFeed $Value) }
        'quarantine' { return (Invoke-ProtectQuarantine $Value $Value2) }
        'audit' { return (Show-ProtectAudit) }
        'test' { return (Invoke-ProtectTest) }
        'check' { return (Invoke-ProtectCheck $Value) }
        'allow' { return (Set-ProtectAllowed $Value) }
        'watch' { Invoke-ProtectWatch; return 0 }
        'start' { return (Start-ProtectShield) }
        'notify' {
            # what the native shield did goes into the audit log here
            if ($Value -match 'blocked|found|careful|sign-in|hosts') { Write-ProtectAudit 'shield' '' '' "${Value}: $Value2" }
            [void](Show-JanOSToast $Value $Value2)
            return 0
        }
        'folders' { return (Set-FolderProtection $Value $Value2) }
        default { Write-Host 'Use: janos protect [status] | on | off | scan | defender | check <file> | allow <file> | quarantine | update | monthly | schedule on|off | feed | audit | test | folders'; return 1 }
    }
}
