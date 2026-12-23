# JanOS Protect, part 2: how one file is judged, and what happens to a bad one. Dot-sourced by protect.ps1.
#   Trust        who signed a program (Authenticode), whether it came from the internet, its SHA-256.
#   Rules        a small reader for YARA rules (the common part of the language, listed at ConvertFrom-YaraRules).
#   Archives     ZIP files are looked into in memory, with limits, so a "zip bomb" cannot fill the PC.
#   Quarantine   a bad file is moved to protect\quarantine with a note (where it was, why, its SHA-256). It can be put
#                back or deleted for good; both only when you say so.
#   Audit log    protect\audit.log: one line for everything JanOS Protect did. Lines are only added, and each carries
#                the hash of the one before it, so a changed or removed line shows. It never leaves this PC.
# Plain ASCII on purpose (PS 5.1 + no BOM).

$ProtectVault = Join-Path $ProtectDir 'quarantine'
$ProtectAudit = Join-Path $ProtectDir 'audit.log'
$ProtectRuleBytes = 16MB          # how much of a file the rules look at
$ProtectArchiveLimits = @{ Entries = 5000; EntryBytes = 32MB; TotalBytes = 256MB; Ratio = 200; Depth = 2 }
$ProtectZipTypes = @('.zip', '.jar', '.docm', '.xlsm', '.pptm', '.appx', '.msix')
$ProtectScriptTypes = @('.bat', '.cmd', '.ps1', '.vbs', '.js', '.wsf', '.hta', '.lnk')
$ProtectSignedTypes = @('.exe', '.msi', '.msix', '.appx', '.dll', '.scr', '.com')
$ProtectLatin = [Text.Encoding]::GetEncoding(28591)     # one character per byte, so a regex can look at bytes

# ---------------------------------------------------------------- the audit log
function Get-TextSha256 {
    param([string]$Text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))) -replace '-', '') } finally { $sha.Dispose() }
}

function Write-ProtectAudit {
    param([string]$Action, [string]$File = '', [string]$Sha256 = '', [string]$Detail = '')
    $mutex = New-Object Threading.Mutex $false, 'Local\JanOSProtectAudit'
    $held = $false
    try {
        try { $held = $mutex.WaitOne(5000) } catch [Threading.AbandonedMutexException] { $held = $true }
        New-Item -ItemType Directory -Force (Split-Path -Parent $ProtectAudit) | Out-Null
        $prev = '0' * 64
        if (Test-Path -LiteralPath $ProtectAudit) {
            $last = Get-Content -LiteralPath $ProtectAudit -Tail 1 -Encoding UTF8
            if ($last -match '^([0-9A-F]{64}) ') { $prev = $Matches[1] }
            (Get-Item -LiteralPath $ProtectAudit -Force).IsReadOnly = $false
        }
        $entry = [ordered]@{ time = (Get-Date).ToString('o', [Globalization.CultureInfo]::InvariantCulture); action = $Action; file = $File; sha256 = $Sha256; detail = $Detail } | ConvertTo-Json -Compress
        [IO.File]::AppendAllText($ProtectAudit, ('{0} {1}{2}' -f (Get-TextSha256 ($prev + $entry)), $entry, "`n"), (New-Object Text.UTF8Encoding($false)))
        (Get-Item -LiteralPath $ProtectAudit -Force).IsReadOnly = $true
    } finally {
        if ($held) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
}

# Is every line still the one that was written? -> @{ Ok; Count; BadLine }
function Test-ProtectAudit {
    $n = 0
    $prev = '0' * 64
    if (Test-Path -LiteralPath $ProtectAudit) {
        foreach ($line in [IO.File]::ReadAllLines($ProtectAudit)) {
            $n++
            if ($line.Length -lt 66 -or (Get-TextSha256 ($prev + $line.Substring(65))) -ne $line.Substring(0, 64)) { return [pscustomobject]@{ Ok = $false; Count = $n; BadLine = $n } }
            $prev = $line.Substring(0, 64)
        }
    }
    return [pscustomobject]@{ Ok = $true; Count = $n; BadLine = 0 }
}

# ---------------------------------------------------------------- trust: what is known about a file before it runs
# Level: trusted (signed, and Windows trusts the signer), unsigned, broken (changed after it was signed), untrusted
# (signed by someone Windows does not know), none (not a kind of file that is signed).
function Get-ProtectTrust {
    param([string]$Path)
    $level = 'none'
    $signer = ''
    if ($ProtectSignedTypes -contains [IO.Path]::GetExtension($Path).ToLower()) {
        $s = Get-AuthenticodeSignature -LiteralPath $Path
        if ($s.SignerCertificate) { $signer = $s.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) }
        $level = switch ([string]$s.Status) { 'Valid' { 'trusted' } 'NotSigned' { 'unsigned' } 'HashMismatch' { 'broken' } 'UnknownError' { 'unsigned' } default { 'untrusted' } }
    }
    return [pscustomobject]@{ Level = $level; Signer = $signer; FromInternet = (Test-FromInternet $Path) }
}

# Windows' own mark on a downloaded file (Zone.Identifier: 3 internet, 4 restricted sites)
function Test-FromInternet {
    param([string]$Path)
    $z = Get-Content -LiteralPath $Path -Stream 'Zone.Identifier' -ErrorAction SilentlyContinue
    return [bool](@($z) -match '^ZoneId=[34]')
}

# ---------------------------------------------------------------- YARA rules
# The part of YARA that JanOS reads: meta; strings: "text" (nocase, wide, ascii, fullword), { hex ?? [2-4] ( A | B ) },
# /regex/i; condition: and, or, not, ( ), $a, $a at N, #a > N, any|all|N of them|($a, $b*), filesize, uint8/16/32(N),
# true, false. Anything else is an error, so a list with a rule JanOS does not understand is never used.
function ConvertFrom-YaraText {
    param([string]$Text, [string]$Mods)
    $chars = [regex]::Unescape($Text).ToCharArray()
    $plain = ($chars | ForEach-Object { [regex]::Escape([string]$_) }) -join ''
    $wide = ($chars | ForEach-Object { [regex]::Escape([string]$_) + '\x00' }) -join ''
    $p = $plain
    if ($Mods -match '\bwide\b') { $p = $(if ($Mods -match '\bascii\b') { "(?:$plain|$wide)" } else { $wide }) }
    if ($Mods -match '\bfullword\b') { $p = "(?<![A-Za-z0-9])$p(?![A-Za-z0-9])" }
    return $p
}

function ConvertFrom-YaraHex {
    param([string]$Hex)
    $out = ''
    foreach ($m in [regex]::Matches($Hex, '\[\s*(\d+)\s*(?:(-)\s*(\d*)\s*)?\]|[0-9A-Fa-f?]{2}|[(|)]|\S')) {
        $t = $m.Value
        if ($t[0] -eq '[') {
            $out += $(if (-not $m.Groups[2].Success) { "[\s\S]{$($m.Groups[1].Value)}" } else { "[\s\S]{$($m.Groups[1].Value),$($m.Groups[3].Value)}" })
        }
        elseif ($t -eq '(') { $out += '(?:' }
        elseif ($t -eq '|' -or $t -eq ')') { $out += $t }
        elseif ($t -eq '??') { $out += '[\s\S]' }
        elseif ($t -match '^[0-9A-Fa-f]{2}$') { $out += "\x$t" }
        elseif ($t -match '^([0-9A-Fa-f])\?$') { $out += "[\x$($Matches[1])0-\x$($Matches[1])F]" }
        elseif ($t -match '^\?([0-9A-Fa-f])$') { $d = $Matches[1]; $out += '[' + ((0..15 | ForEach-Object { '\x{0:X}{1}' -f $_, $d }) -join '') + ']' }
        else { throw "a hex string has '$t'" }
    }
    return $out
}

function ConvertFrom-YaraRules {
    param([string]$Text)
    # comments out (not inside "text"), then rule by rule
    $src = [regex]::Replace($Text, '"(?:\\.|[^"\\])*"|//[^\n]*|/\*[\s\S]*?\*/', { param($m) if ($m.Value[0] -eq '"') { $m.Value } else { ' ' } })
    $rules = @()
    $pos = 0
    $head = [regex]'\G\s*rule\s+([A-Za-z_]\w*)\s*(?::[\w\s]*)?\{\s*(?:meta\s*:([\s\S]*?))?(?:strings\s*:([\s\S]*?))?condition\s*:([^{}]*)\}'
    while ($src.Substring($pos).Trim()) {
        $m = $head.Match($src, $pos)
        if (-not $m.Success) { throw "this is not a rule JanOS can read: $($src.Substring($pos).Trim().Substring(0, [Math]::Min(60, $src.Substring($pos).Trim().Length)))" }
        $pos = $m.Index + $m.Length
        $name = $m.Groups[1].Value
        $meta = @{}
        foreach ($x in [regex]::Matches($m.Groups[2].Value, '(\w+)\s*=\s*(?:"((?:\\.|[^"\\])*)"|(\S+))')) { $meta[$x.Groups[1].Value] = $x.Groups[2].Value + $x.Groups[3].Value }
        $strings = [ordered]@{}
        $body = $m.Groups[3].Value
        $at = 0
        $one = [regex]'\G\s*\$(\w+)\s*=\s*(?:"((?:\\.|[^"\\])*)"|\{([^}]*)\}|/((?:\\.|[^/\\\n])+)/([is]*))((?:\s+(?:nocase|wide|ascii|fullword)\b)*)'
        while ($body.Substring($at).Trim()) {
            $s = $one.Match($body, $at)
            if (-not $s.Success) { throw "rule ${name}: a string JanOS cannot read" }
            $at = $s.Index + $s.Length
            $mods = $s.Groups[6].Value
            $opt = [Text.RegularExpressions.RegexOptions]::CultureInvariant
            if ($mods -match '\bnocase\b' -or $s.Groups[5].Value.Contains('i')) { $opt = $opt -bor [Text.RegularExpressions.RegexOptions]::IgnoreCase }
            if ($s.Groups[5].Value.Contains('s')) { $opt = $opt -bor [Text.RegularExpressions.RegexOptions]::Singleline }
            if ($s.Groups[2].Success) { $p = ConvertFrom-YaraText $s.Groups[2].Value $mods }
            elseif ($s.Groups[3].Success) { $p = ConvertFrom-YaraHex $s.Groups[3].Value }
            else { $p = $s.Groups[4].Value }
            if (-not $p) { throw "rule ${name}: an empty string" }
            # a rule may never hold the scan up: it gets two seconds for one file
            $strings[$s.Groups[1].Value] = New-Object regex $p, $opt, ([TimeSpan]::FromSeconds(2))
        }
        $tokens = New-Object Collections.Queue
        foreach ($t in [regex]::Matches($m.Groups[4].Value, '\$\w+\*?|#\w+|0x[0-9A-Fa-f]+|\d+(?:KB|MB)?|\w+|==|!=|<=|>=|[<>(),]|\S')) { $tokens.Enqueue($t.Value) }
        $tree = Read-YaraOr $tokens $strings
        if ($tokens.Count) { throw "rule ${name}: the condition has '$($tokens.Peek())'" }
        $rules += [pscustomobject]@{ Name = $name; Meta = $meta; Strings = $strings; Condition = $tree }
    }
    return , $rules
}

# the condition as a tree: @('and', a, b), @('has', 'x') ...
function Read-YaraOr { param($T, $S) $a = Read-YaraAnd $T $S; while ($T.Count -and $T.Peek() -eq 'or') { [void]$T.Dequeue(); $a = @('or', $a, (Read-YaraAnd $T $S)) }; return , $a }
function Read-YaraAnd { param($T, $S) $a = Read-YaraNot $T $S; while ($T.Count -and $T.Peek() -eq 'and') { [void]$T.Dequeue(); $a = @('and', $a, (Read-YaraNot $T $S)) }; return , $a }
function Read-YaraNot { param($T, $S) if ($T.Count -and $T.Peek() -eq 'not') { [void]$T.Dequeue(); return , @('not', (Read-YaraNot $T $S)) }; return , (Read-YaraOne $T $S) }

function ConvertTo-YaraNumber {
    param([string]$T)
    if ($T -match '^0x([0-9A-Fa-f]+)$') { return [Convert]::ToInt64($Matches[1], 16) }
    if ($T -match '^(\d+)(KB|MB)?$') { return [long]$Matches[1] * $(if ($Matches[2] -eq 'KB') { 1024 } elseif ($Matches[2] -eq 'MB') { 1048576 } else { 1 }) }
    throw "a number was expected, not '$T'"
}

function Read-YaraToken { param($T, [string]$Want) if (-not $T.Count) { throw 'the condition ends too early' }; $x = $T.Dequeue(); if ($Want -and $x -ne $Want) { throw "'$Want' was expected, not '$x'" }; return $x }

function Read-YaraOne {
    param($T, $S)
    $x = Read-YaraToken $T
    if ($x -eq '(') { $a = Read-YaraOr $T $S; [void](Read-YaraToken $T ')'); return , $a }
    if ($x -eq 'true' -or $x -eq 'false') { return , @('is', ($x -eq 'true')) }
    if ($x -match '^\$(\w+)$') {
        $id = $Matches[1]
        if (-not $S.Contains($id)) { throw "there is no string `$$id" }
        if ($T.Count -and $T.Peek() -eq 'at') { [void]$T.Dequeue(); return , @('at', $id, (ConvertTo-YaraNumber (Read-YaraToken $T))) }
        return , @('has', $id)
    }
    if ($x -eq 'any' -or $x -eq 'all' -or ($x -match '^\d+$' -and $T.Count -and $T.Peek() -eq 'of')) {
        [void](Read-YaraToken $T 'of')
        $ids = @()
        $w = Read-YaraToken $T
        if ($w -eq 'them') { $ids = @($S.Keys) }
        elseif ($w -eq '(') {
            do {
                $n = Read-YaraToken $T
                if ($n -notmatch '^\$(\w+)(\*?)$') { throw "a string was expected, not '$n'" }
                $id = $Matches[1]
                $star = $Matches[2]
                $found = @($S.Keys | Where-Object { $_ -ceq $id -or ($star -and $_.StartsWith($id, [StringComparison]::Ordinal)) })
                if (-not $found.Count) { throw "there is no string $n" }
                $ids += $found
                $n = Read-YaraToken $T
            } while ($n -eq ',')
            if ($n -ne ')') { throw "')' was expected, not '$n'" }
        }
        else { throw "'them' was expected, not '$w'" }
        $need = $(if ($x -eq 'any') { 1 } elseif ($x -eq 'all') { $ids.Count } else { [int]$x })
        return , @('of', $need, $ids)
    }
    # a number on the left: #a, filesize, uint16(0)
    if ($x -match '^#(\w+)$') { if (-not $S.Contains($Matches[1])) { throw "there is no string `$$($Matches[1])" }; $left = @('count', $Matches[1]) }
    elseif ($x -eq 'filesize') { $left = @('filesize') }
    elseif ($x -match '^uint(8|16|32)$') { $bytes = [int]$Matches[1] / 8; [void](Read-YaraToken $T '('); $o = ConvertTo-YaraNumber (Read-YaraToken $T); [void](Read-YaraToken $T ')'); $left = @('uint', $bytes, $o) }
    else { throw "JanOS does not know '$x'" }
    $op = Read-YaraToken $T
    if (@('==', '!=', '<', '>', '<=', '>=') -notcontains $op) { throw "a comparison was expected, not '$op'" }
    return , @('cmp', $left, $op, (ConvertTo-YaraNumber (Read-YaraToken $T)))
}

function Test-YaraTree {
    param($N, $S, [string]$Data, [long]$Size)
    switch ($N[0]) {
        'and' { return ((Test-YaraTree $N[1] $S $Data $Size) -and (Test-YaraTree $N[2] $S $Data $Size)) }
        'or' { return ((Test-YaraTree $N[1] $S $Data $Size) -or (Test-YaraTree $N[2] $S $Data $Size)) }
        'not' { return (-not (Test-YaraTree $N[1] $S $Data $Size)) }
        'is' { return $N[1] }
        'has' { return $S[$N[1]].IsMatch($Data) }
        'at' { $m = $S[$N[1]].Match($Data, [int][Math]::Min($N[2], $Data.Length)); return ($m.Success -and $m.Index -eq $N[2]) }
        'of' { $hits = 0; foreach ($id in $N[2]) { if ($S[$id].IsMatch($Data)) { $hits++ } }; return ($hits -ge $N[1]) }
        'cmp' {
            $l = $N[1]
            $v = switch ($l[0]) {
                'filesize' { $Size }
                'count' { [long]$S[$l[1]].Matches($Data).Count }
                'uint' { if ($l[2] + $l[1] -gt $Data.Length) { [long]-1 } else { $sum = [long]0; for ($i = $l[1] - 1; $i -ge 0; $i--) { $sum = $sum * 256 + [int]$Data[[int]($l[2] + $i)] }; $sum } }
            }
            switch ($N[2]) { '==' { return $v -eq $N[3] } '!=' { return $v -ne $N[3] } '<' { return $v -lt $N[3] } '>' { return $v -gt $N[3] } '<=' { return $v -le $N[3] } default { return $v -ge $N[3] } }
        }
    }
    return $false
}

# The first rule that matches; rules that mean malware come before those that only warn.
function Find-YaraMatch {
    param([string]$Data, [long]$Size, $Yara, [bool]$Outside = $false)
    $warn = $null
    foreach ($r in $Yara) {
        # meta only = "outside": a rule for what came from the internet or a plugged-in drive, not for your own scripts
        if ($r.Meta['only'] -eq 'outside' -and -not $Outside) { continue }
        if ($warn -and $r.Meta['severity'] -ne 'malware') { continue }
        try { $hit = Test-YaraTree $r.Condition $r.Strings $Data $Size } catch [Text.RegularExpressions.RegexMatchTimeoutException] { continue }
        if (-not $hit) { continue }
        if ($r.Meta['severity'] -eq 'malware') { return $r }
        $warn = $r
    }
    return $warn
}

# ---------------------------------------------------------------- one file, judged
function New-ProtectVerdict { param([string]$Kind, [string]$Why = '', [string]$Sha256 = '', [string]$Level = '') [pscustomobject]@{ Kind = $Kind; Why = $Why; Sha256 = $Sha256; Trust = $Level } }

function Get-BytesSha256 {
    param([byte[]]$Bytes)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes)) -replace '-', '') } finally { $sha.Dispose() }
}

# What the lists and rules say about some bytes. Kind: malware, suspicious or clean.
function Get-BytesVerdict {
    param([byte[]]$Bytes, [string]$Name, $Rules, [string]$Hash = '', [long]$Size = -1, [bool]$Outside = $false)
    if (-not $Hash) { $Hash = Get-BytesSha256 $Bytes }
    if ($Size -lt 0) { $Size = $Bytes.Length }
    if ($Rules.Signatures[$Hash]) { return New-ProtectVerdict 'malware' $Rules.Signatures[$Hash] $Hash }
    if ($Rules.Yara -and $Rules.Yara.Count) {
        $data = $ProtectLatin.GetString($Bytes)
        # a script can be saved with 8 or 16 bits for a letter; a shortcut tells what it runs, wherever it came from
        $ext = [IO.Path]::GetExtension($Name).ToLower()
        $script = $ProtectScriptTypes -contains $ext
        if ($script) { $data = $data.Replace("`0", ''); if ($data.StartsWith("$([char]255)$([char]254)", [StringComparison]::Ordinal)) { $data = $data.Substring(2) } }
        $r = Find-YaraMatch $data $Size $Rules.Yara ($script -and ($Outside -or $ext -eq '.lnk'))
        if ($r) {
            if ($r.Meta['severity'] -eq 'malware') { return New-ProtectVerdict 'malware' $r.Name $Hash }
            return New-ProtectVerdict 'suspicious' $(if ($r.Meta['description']) { $r.Meta['description'] } else { "it matches the rule $($r.Name)" }) $Hash
        }
    }
    return New-ProtectVerdict 'clean' '' $Hash
}

# A ZIP is read entry by entry in memory; nothing in it is written to the disk. The limits hold for what really comes
# out, not for what the archive says about itself. $Used carries the total through archives inside archives.
function Get-ArchiveVerdict {
    param([IO.Stream]$Stream, $Rules, [int]$Depth = 1, [hashtable]$Used = @{ Total = [long]0 })
    Add-Type -AssemblyName System.IO.Compression
    $lim = $ProtectArchiveLimits
    $worst = New-ProtectVerdict 'clean'
    try { $zip = New-Object IO.Compression.ZipArchive $Stream, ([IO.Compression.ZipArchiveMode]::Read), $true } catch { return New-ProtectVerdict 'clean' }
    try {
        if ($zip.Entries.Count -gt $lim.Entries) { $entries = @($zip.Entries | Select-Object -First $lim.Entries) } else { $entries = $zip.Entries }
        foreach ($e in $entries) {
            if (-not $e.Name) { continue }
            $why = Get-SuspiciousReason $e.Name
            if ($why -and $worst.Kind -eq 'clean') { $worst = New-ProtectVerdict 'suspicious' "inside it is `"$($e.Name)`", $why" }
            if (-not (Test-RiskyFile $e.Name)) { continue }
            $buf = New-Object byte[] 81920
            $mem = New-Object IO.MemoryStream
            try {
                $in = $e.Open()
                try {
                    while (($n = $in.Read($buf, 0, $buf.Length)) -gt 0) {
                        $Used.Total += $n
                        if ($Used.Total -gt $lim.TotalBytes -or ($mem.Length -gt 8MB -and $mem.Length / [Math]::Max(1, $e.CompressedLength) -gt $lim.Ratio)) {
                            return New-ProtectVerdict 'suspicious' 'it unpacks to far more than its size, like a "zip bomb"'
                        }
                        if ($mem.Length + $n -gt $lim.EntryBytes) { $mem.SetLength(0); break }      # too big to look into
                        $mem.Write($buf, 0, $n)
                    }
                } finally { $in.Dispose() }
                if (-not $mem.Length) { continue }
                $v = Get-BytesVerdict $mem.ToArray() $e.Name $Rules -Outside ([bool]$Used.Outside)
                if ($v.Kind -eq 'malware') { return $v }
                if ($v.Kind -eq 'suspicious' -and $worst.Kind -eq 'clean') { $worst = $v }
                if ($Depth -lt $lim.Depth -and $ProtectZipTypes -contains [IO.Path]::GetExtension($e.Name).ToLower()) {
                    $mem.Position = 0
                    $v = Get-ArchiveVerdict $mem $Rules ($Depth + 1) $Used
                    if ($v.Kind -eq 'malware') { return $v }
                    if ($v.Kind -eq 'suspicious' -and $worst.Kind -eq 'clean') { $worst = $v }
                }
            } catch [IO.InvalidDataException] { continue }       # locked with a password, or damaged
            catch [IO.IOException] { continue }
            finally { $mem.Dispose() }
        }
    } finally { $zip.Dispose() }
    return $worst
}

# Is this really a program, whatever its name says?
function Test-ProgramFile {
    param([string]$Path)
    $s = [IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite, Delete')
    try {
        $b = New-Object byte[] 64
        if ($s.Read($b, 0, 64) -lt 64 -or $b[0] -ne 0x4D -or $b[1] -ne 0x5A) { return $false }
        $at = [BitConverter]::ToInt32($b, 0x3C)
        if ($at -lt 0 -or $at -gt $s.Length - 4) { return $false }
        $s.Position = $at
        return ($s.Read($b, 0, 4) -eq 4 -and $b[0] -eq 0x50 -and $b[1] -eq 0x45 -and $b[2] -eq 0 -and $b[3] -eq 0)
    } finally { $s.Dispose() }
}

# The whole judgement of a file on the disk. Kind: malware, suspicious, clean, allowed, skipped.
# -Outside: it is on a drive that was plugged in. -Scanner: Microsoft Defender's, asked about files from outside.
function Get-ProtectVerdict {
    param([string]$Path, $Rules, [string[]]$StartupDir = @(), [string[]]$Allowed = $null, [switch]$Outside, [string]$Scanner = '')
    $nameWhy = Get-SuspiciousReason $Path $StartupDir
    if (-not (Test-RiskyFile $Path)) {
        if (-not $nameWhy -and (Test-PaperFile $Path)) { try { if (Test-ProgramFile $Path) { $nameWhy = 'it is a program, not the document or picture its name says' } } catch { return New-ProtectVerdict 'skipped' } }
        if (-not $nameWhy) { return New-ProtectVerdict 'skipped' }
        try { $hash = Get-FileSha256 $Path } catch { $hash = '' }
        if ($null -eq $Allowed) { $Allowed = Get-ProtectAllowed }
        if ($hash -and $Allowed -contains $hash) { return New-ProtectVerdict 'allowed' '' $hash }
        if ($hash -and $Rules.Signatures[$hash]) { return New-ProtectVerdict 'malware' $Rules.Signatures[$hash] $hash }
        return New-ProtectVerdict 'suspicious' $nameWhy $hash
    }
    $f = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $f -or $f.PSIsContainer -or $f.Length -gt $ProtectMaxBytes) { return New-ProtectVerdict 'skipped' }
    if ($null -eq $Allowed) { $Allowed = Get-ProtectAllowed }
    try {
        if ($f.Length -le $ProtectRuleBytes) { $bytes = [IO.File]::ReadAllBytes($f.FullName); $hash = Get-BytesSha256 $bytes }
        else {
            $hash = Get-FileSha256 $f.FullName
            $bytes = New-Object byte[] ([int]$ProtectRuleBytes)
            $s = [IO.File]::Open($f.FullName, 'Open', 'Read', 'ReadWrite, Delete')
            try { $n = $s.Read($bytes, 0, $bytes.Length); if ($n -lt $bytes.Length) { [Array]::Resize([ref]$bytes, $n) } } finally { $s.Dispose() }
        }
    } catch { return New-ProtectVerdict 'skipped' }         # still being written, or locked
    if ($Allowed -contains $hash) { return New-ProtectVerdict 'allowed' '' $hash }
    $internet = Test-FromInternet $f.FullName
    $away = $Outside -or $internet
    $v = Get-BytesVerdict $bytes $f.Name $Rules $hash $f.Length $away
    if ($v.Kind -eq 'malware') { return $v }
    if ($Scanner -and $away) {
        # Defender's real-time protection sees every file already; the ones from outside are shown to its full scanner
        try { $hit = Invoke-DefenderFileScan $f.FullName $Scanner } catch { $hit = $null; Write-ProtectLog $_.Exception.Message }
        if ($hit) { return New-ProtectVerdict 'malware' "$hit, Microsoft Defender" $hash }
    }
    if ($ProtectZipTypes -contains $f.Extension.ToLower()) {
        try {
            $s = [IO.File]::Open($f.FullName, 'Open', 'Read', 'ReadWrite, Delete')
            try { $z = Get-ArchiveVerdict $s $Rules 1 @{ Total = [long]0; Outside = $away } } finally { $s.Dispose() }
            if ($z.Kind -eq 'malware') { return New-ProtectVerdict 'malware' $z.Why $hash }
            if ($z.Kind -eq 'suspicious' -and $v.Kind -eq 'clean') { $v = New-ProtectVerdict 'suspicious' $z.Why $hash }
        } catch { Write-Verbose "not looked into: $Path" }
    }
    if ($v.Kind -eq 'suspicious') { return $v }
    if ($nameWhy) { return New-ProtectVerdict 'suspicious' $nameWhy $hash }
    # who signed it: only asked for programs from the internet (Windows' SmartScreen asks again when one is opened)
    if ($ProtectSignedTypes -contains $f.Extension.ToLower() -and $internet) {
        $t = Get-ProtectTrust $f.FullName
        if ($t.Level -eq 'broken') { return New-ProtectVerdict 'suspicious' 'it was changed after its maker signed it' $hash $t.Level }
        return New-ProtectVerdict 'clean' '' $hash $t.Level
    }
    return $v
}

# ---------------------------------------------------------------- the quarantine
function Test-QuarantineId { param([string]$Id) return ($Id -match '^\d{14}-[0-9a-f]{8}$') }

function Initialize-ProtectVault {
    if (Test-Path -LiteralPath $ProtectVault) { return }
    $d = New-Item -ItemType Directory -Force $ProtectVault
    # only this user, the system and administrators can open the folder
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in ([Security.Principal.WindowsIdentity]::GetCurrent().User.Value), 'S-1-5-18', 'S-1-5-32-544') {
        $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit, ObjectInherit', 'None', 'Allow')))
    }
    $d.SetAccessControl($acl)
}

# nobody can run a file in the quarantine ($On), or everybody can again
function Set-QuarantineLock {
    param([string]$Path, [bool]$On)
    $f = Get-Item -LiteralPath $Path -Force
    $acl = $f.GetAccessControl('Access')
    $rule = New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier 'S-1-1-0'), 'ExecuteFile', 'Deny')
    if ($On) { $acl.AddAccessRule($rule) } else { [void]$acl.RemoveAccessRule($rule); $acl.SetAccessRuleProtection($false, $false) }
    $f.SetAccessControl($acl)
}

# Moves a file, also to another drive (then: copied, compared, and only then the first one removed).
function Move-FileSafely {
    param([string]$From, [string]$To, [string]$Sha256)
    if ([IO.Path]::GetPathRoot($From) -eq [IO.Path]::GetPathRoot($To)) { [IO.File]::Move($From, $To); return }
    [IO.File]::Copy($From, $To, $false)
    if ((Get-FileSha256 $To) -ne $Sha256) { [IO.File]::Delete($To); throw 'the copy is not the same as the file' }
    [IO.File]::Delete($From)
}

# -> the id of the file in the quarantine. Throws, with the file where it was, when it cannot be moved.
function Add-ProtectQuarantine {
    param([string]$Path, [string]$Reason)
    $f = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    $hash = Get-FileSha256 $f.FullName
    $id = (Get-Date).ToString('yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    Initialize-ProtectVault
    $data = Join-Path $ProtectVault "$id.quarantined"
    $note = Join-Path $ProtectVault "$id.json"
    [ordered]@{ id = $id; name = $f.Name; from = $f.FullName; reason = $Reason; sha256 = $hash; size = $f.Length; when = (Get-Date).ToString('s', [Globalization.CultureInfo]::InvariantCulture) } |
        ConvertTo-Json | Set-Content -LiteralPath $note -Encoding UTF8
    try { Move-FileSafely $f.FullName $data $hash } catch {
        Remove-Item -LiteralPath $note -Force -ErrorAction SilentlyContinue
        Write-ProtectAudit 'quarantine failed' $Path $hash $_.Exception.Message
        throw
    }
    try { Set-QuarantineLock $data $true } catch { Write-Verbose "not locked: $($_.Exception.Message)" }
    Write-ProtectAudit 'quarantined' $Path $hash "$Reason (id $id)"
    return $id
}

function Get-ProtectQuarantine {
    if (-not (Test-Path -LiteralPath $ProtectVault)) { return @() }
    return @(Get-ChildItem -LiteralPath $ProtectVault -Filter '*.json' -File | Where-Object { Test-QuarantineId $_.BaseName } | ForEach-Object {
            try { $o = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $o = $null }
            if ($o -and $o.id -eq $_.BaseName -and (Test-Path -LiteralPath (Join-Path $ProtectVault "$($o.id).quarantined"))) { $o }
        } | Sort-Object when -Descending)
}

function Get-QuarantineItem {
    param([string]$Id)
    if (-not (Test-QuarantineId $Id)) { throw 'this is not an id from the quarantine' }
    $o = Get-ProtectQuarantine | Where-Object { $_.id -eq $Id }
    if (-not $o) { throw 'this file is not in the quarantine' }
    return $o
}

# Puts a file back where it was (or beside a new one of the same name). -> where it is now. The file is then allowed:
# otherwise it would be moved again at once.
function Restore-ProtectQuarantine {
    param([string]$Id)
    $o = Get-QuarantineItem $Id
    $data = Join-Path $ProtectVault "$Id.quarantined"
    if ((Get-FileSha256 $data) -ne $o.sha256) {
        Write-ProtectAudit 'restore refused' $o.from $o.sha256 'the file in the quarantine is not the one that was put there'
        throw 'the file in the quarantine was changed, so it is not put back'
    }
    $dir = [IO.Path]::GetDirectoryName([string]$o.from)
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) { $dir = [Environment]::GetFolderPath('Desktop') }
    $name = [IO.Path]::GetFileName([string]$o.from)
    $to = Join-Path $dir $name
    for ($i = 2; Test-Path -LiteralPath $to; $i++) { $to = Join-Path $dir ('{0} ({1}){2}' -f [IO.Path]::GetFileNameWithoutExtension($name), $i, [IO.Path]::GetExtension($name)) }
    if ((Get-ProtectAllowed) -notcontains $o.sha256) { Add-Content -LiteralPath $ProtectAllowFile -Value "$($o.sha256) $name" -Encoding UTF8 }
    try { Set-QuarantineLock $data $false } catch { Write-Verbose "lock: $($_.Exception.Message)" }
    Move-FileSafely $data $to $o.sha256
    Remove-Item -LiteralPath (Join-Path $ProtectVault "$Id.json") -Force
    Write-ProtectAudit 'restored' $to $o.sha256 "by you; allowed from now on (id $Id)"
    return $to
}

# Deletes a file in the quarantine for good; the audit log keeps its name and SHA-256.
function Remove-ProtectQuarantine {
    param([string]$Id)
    $o = Get-QuarantineItem $Id
    $data = Join-Path $ProtectVault "$Id.quarantined"
    try { Set-QuarantineLock $data $false } catch { Write-Verbose "lock: $($_.Exception.Message)" }
    Remove-Item -LiteralPath $data -Force -ErrorAction Stop
    Remove-Item -LiteralPath (Join-Path $ProtectVault "$Id.json") -Force
    Write-ProtectAudit 'deleted' $o.from $o.sha256 "by you, for good (id $Id)"
}
