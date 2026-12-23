# JanOS Protect, part 3: the signed list of known bad files and rules, and the monthly security update.
# Dot-sourced by protect.ps1.
#   Feed         protect-rules.json and its signature, protect-rules.json.sig, read over HTTPS from the JanOS
#                repository, or from another address: janos protect feed https://...
#   Signature    ECDSA P-256 with SHA-256, the strongest modern kind that Windows PowerShell 5.1 checks by itself
#                (it has no Ed25519). The public key comes with JanOS (rules\protect-key.txt). The private key is not in
#                the project: tools\protect-sign.ps1 makes and uses it on the PC of whoever publishes the list.
#   Swap         a new list is checked, tried, and only then takes the old one's place. The old one is kept: if the new
#                one is not right after all, the old one comes back.
#   Every month  janos protect monthly (the task from src\protect-monthly.xml, on the 15th, after Microsoft's monthly
#                security updates): this list, Microsoft Defender's signatures, and a look at Windows' updates.
# Plain ASCII on purpose (PS 5.1 + no BOM).

$ProtectFeedDefault = "https://raw.githubusercontent.com/$JanOSRepo/main/rules/protect-rules.json"
$ProtectPreviousFile = Join-Path $ProtectDir 'rules.previous.json'
$ProtectMaxFeed = 5MB
$ProtectSignedPrefix = "janos-protect-rules-v1`n"      # what is signed says what it is for

function Get-ProtectKeyFile {
    foreach ($f in (Join-Path $PackageDir 'rules\protect-key.txt'), (Join-Path $AppDir 'rules\protect-key.txt')) { if (Test-Path -LiteralPath $f) { return $f } }
    return $null
}

# the public key, or $null when this JanOS has none
function Get-ProtectPublicKey {
    $f = Get-ProtectKeyFile
    if (-not $f) { return $null }
    $t = (@(Get-Content -LiteralPath $f | Where-Object { $_ -and $_ -notmatch '^\s*#' }) -join '').Trim()
    if (-not $t) { return $null }
    return , [Convert]::FromBase64String($t)
}

# line ends do not count: Git changes them on some PCs
function Get-ProtectSignedBytes { param([string]$Json) return , [Text.Encoding]::UTF8.GetBytes($ProtectSignedPrefix + $Json.Replace("`r`n", "`n")) }

# Is this text signed with the key? Anything unexpected means no.
function Test-ProtectSignature {
    param([string]$Json, [string]$Signature, [byte[]]$PublicKey)
    if (-not $PublicKey -or -not $Signature) { return $false }
    $lines = @($Signature -split "`r?`n" | Where-Object { $_ })
    if ($lines.Count -ne 2 -or $lines[0] -ne 'janos-protect-signature-v1') { return $false }
    try {
        $key = [Security.Cryptography.CngKey]::Import($PublicKey, [Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
        if ($key.Algorithm -ne [Security.Cryptography.CngAlgorithm]::ECDsaP256) { return $false }
        $e = New-Object Security.Cryptography.ECDsaCng $key
        try {
            $e.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
            return $e.VerifyData((Get-ProtectSignedBytes $Json), [Convert]::FromBase64String($lines[1]))
        } finally { $e.Dispose(); $key.Dispose() }
    } catch { return $false }
}

# A downloaded list is used only while its signature is right, also later from the disk. $null when it is not.
function Read-SignedRules {
    param([string]$File, [byte[]]$PublicKey)
    if (-not (Test-Path -LiteralPath $File) -or -not (Test-Path -LiteralPath "$File.sig")) { return $null }
    try {
        $json = [IO.File]::ReadAllText($File)
        if (-not (Test-ProtectSignature $json ([IO.File]::ReadAllText("$File.sig")) $PublicKey)) { return $null }
        return (ConvertFrom-ProtectRules $json)
    } catch { return $null }
}

# Does the list do its work? Its own harmless sample must be found, and an ordinary text must not.
function Test-ProtectRulesWork {
    param($Rules)
    $sample = [Text.Encoding]::ASCII.GetBytes($ProtectTestText)
    if ((Get-BytesVerdict $sample $ProtectTestName $Rules).Kind -ne 'malware') { return $false }
    return ((Get-BytesVerdict ([Text.Encoding]::ASCII.GetBytes("@echo off`r`necho hello`r`n")) 'hello.cmd' $Rules).Kind -eq 'clean')
}

function Move-RulesPair {
    param([string]$From, [string]$To)
    foreach ($end in '', '.sig') {
        if (Test-Path -LiteralPath ($To + $end)) { [IO.File]::Replace($From + $end, $To + $end, [NullString]::Value) } else { [IO.File]::Move($From + $end, $To + $end) }
    }
}

# Puts a new list in place. Throws when it is not right, with the old list in use again.
# -AfterSwap is for the tests: it stands for whatever could go wrong between the swap and the last check.
function Install-ProtectBundle {
    param([string]$Json, [string]$Signature, [version]$Have, [scriptblock]$AfterSwap)
    $key = Get-ProtectPublicKey
    if (-not $key) { throw 'no signing key is set up' }
    if (-not (Test-ProtectSignature $Json $Signature $key)) { Write-ProtectAudit 'update refused' '' '' 'the signature is not right'; throw 'its signature is not right, so it is not used' }
    $new = ConvertFrom-ProtectRules $Json
    if ($new.Version -le $Have) { throw "it is not newer than $Have" }
    if (-not (Test-ProtectRulesWork $new)) { Write-ProtectAudit 'update refused' '' '' "$($new.Version) does not pass its own test"; throw 'it does not pass its own test' }
    if ($script:DryRunMode) { return $new }
    New-Item -ItemType Directory -Force $ProtectDir | Out-Null
    $utf8 = New-Object Text.UTF8Encoding($false)
    $next = Join-Path $ProtectDir 'rules.new.json'
    [IO.File]::WriteAllText($next, $Json, $utf8)
    [IO.File]::WriteAllText("$next.sig", $Signature, $utf8)
    # the list in use is kept only when it is a good one
    $old = [bool](Read-SignedRules $ProtectRulesFile $key)
    if ($old) { foreach ($end in '', '.sig') { [IO.File]::Copy($ProtectRulesFile + $end, $ProtectPreviousFile + $end, $true) } }
    try {
        Move-RulesPair $next $ProtectRulesFile
        if ($AfterSwap) { & $AfterSwap }
        $now = Read-SignedRules $ProtectRulesFile $key
        if (-not $now -or $now.Version -ne $new.Version) { throw 'what was written is not what was downloaded' }
    } catch {
        $why = $_.Exception.Message
        if ($old) { foreach ($end in '', '.sig') { [IO.File]::Copy($ProtectPreviousFile + $end, $ProtectRulesFile + $end, $true) } }
        else { Remove-Item -LiteralPath $ProtectRulesFile, "$ProtectRulesFile.sig" -Force -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath $next, "$next.sig" -Force -ErrorAction SilentlyContinue
        Write-ProtectAudit 'update rolled back' '' '' "$($new.Version): $why"
        throw "the new list was taken back ($why); the one before is in use"
    }
    Write-ProtectAudit 'updated' '' (Get-TextSha256 $Json) "signatures $Have -> $($new.Version)"
    return $new
}

function Get-ProtectFeed {
    $u = [string](Read-State $UserStateFile)['ProtectFeed']
    if ($u) { return $u }
    return $ProtectFeedDefault
}

# janos protect feed [https://.../protect-rules.json | default]
function Set-ProtectFeed {
    param([string]$Url)
    if (-not $Url) { Write-Host "  $(Get-ProtectFeed)"; return 0 }
    $state = Read-State $UserStateFile
    if ($Url -eq 'default') { $state.Remove('ProtectFeed') | Out-Null }
    else {
        $u = $Url -as [uri]
        if (-not $u -or $u.Scheme -ne 'https' -or -not $u.Host) { Write-Host '  The address must begin with https://' -ForegroundColor Yellow; return 1 }
        $state['ProtectFeed'] = $u.AbsoluteUri
    }
    Invoke-Change "read the JanOS Protect list from $(if ($Url -eq 'default') { $ProtectFeedDefault } else { $Url }) (it must still be signed with JanOS's key)" { Save-State $state $UserStateFile }
    return 0
}

function Get-FeedText {
    param([string]$Url)
    $r = Invoke-WebRequest -UseBasicParsing -Headers $UserAgentHeader -Uri $Url -TimeoutSec 20 -MaximumRedirection 0 -ErrorAction Stop
    $t = $r.Content
    if ($t -is [byte[]]) { $t = [Text.Encoding]::UTF8.GetString($t) }
    if ($t.Length -gt $ProtectMaxFeed) { throw 'the list is too big' }
    return $t
}

# Looks for a newer list. -> @{ State = updated | current | nokey | failed; Text; Version }
function Invoke-ProtectRulesUpdate {
    param([scriptblock]$Read = { param($Url) Get-FeedText $Url })
    $have = Get-ProtectRules
    $r = { param($State, $Text, $Version) [pscustomobject]@{ State = $State; Text = "signatures: $Text"; Version = $Version } }
    if (-not (Get-ProtectPublicKey)) { return (& $r 'nokey' "$($have.Version), the list that came with JanOS (no signing key is set up yet, so no list is downloaded)" $have.Version) }
    $feed = Get-ProtectFeed
    try {
        Write-ProtectProgress 15 'Asking for the newest list'
        $json = & $Read $feed
        $new = ConvertFrom-ProtectRules $json
        if ($new.Version -le $have.Version) { return (& $r 'current' "$($have.Version), up to date" $have.Version) }
        Write-ProtectProgress 40 "Downloading $($new.Version)"
        $sig = & $Read "$feed.sig"
        Write-ProtectProgress 60 'Checking its signature'
        $new = Install-ProtectBundle $json $sig $have.Version
    } catch { return (& $r 'failed' "could not update ($($_.Exception.Message)); using $($have.Version)" $have.Version) }
    if ($script:DryRunMode) { return (& $r 'current' "$($new.Version) is signed and right (dry run: not put in place)" $have.Version) }
    return (& $r 'updated' "updated $($have.Version) -> $($new.Version) ($($new.Signatures.Count) known files, $($new.Yara.Count) rules)" $new.Version)
}

function Update-ProtectRules { return (Invoke-ProtectRulesUpdate).Text }

# ---------------------------------------------------------------- the monthly security update
function Get-ProtectMonthlyXml {
    $t = [IO.File]::ReadAllText((Join-Path $SrcDir 'protect-monthly.xml'))
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $t = $t.Replace('{USER}', $user).Replace('{PROGRAM}', [Security.SecurityElement]::Escape($RunExe))
    return $t.Replace('{ARGUMENTS}', [Security.SecurityElement]::Escape(('"{0}" protect monthly -Quiet' -f (Get-JanOSScript))))
}

function Set-ProtectMonthly {
    param([bool]$On)
    $state = Read-State $UserStateFile
    if ($On) {
        Invoke-Change "update JanOS Protect every month by itself (task `"$($ProtectTasks.Monthly)`", on the 15th)" {
            if (-not (Build-JanOSProgram 'JanOSRun')) { throw 'JanOSRun.exe could not be built' }
            Register-ScheduledTask -TaskName $ProtectTasks.Monthly -Xml (Get-ProtectMonthlyXml) -Force | Out-Null
            $state.Remove('ProtectMonthlyOff') | Out-Null
            Save-State $state $UserStateFile
        }
    } else {
        Invoke-Change 'stop the monthly JanOS Protect update' {
            Unregister-JanOSTask $ProtectTasks.Monthly
            $state['ProtectMonthlyOff'] = $true
            Save-State $state $UserStateFile
        }
    }
    return 0
}

# Microsoft Defender's own signatures. -> a short text
function Update-DefenderSignatures {
    $mp = Get-MpCmdRun
    $def = Get-DefenderStatus
    if (-not $mp -or -not $def -or -not $def.On) { return @{ Ok = $false; Text = 'Microsoft Defender is not in charge on this PC' } }
    & $mp -SignatureUpdate | Out-Null
    $code = $LASTEXITCODE
    $def = Get-DefenderStatus
    $day = $(if ($def -and $def.Signatures) { ' (from {0:yyyy-MM-dd})' -f $def.Signatures } else { '' })
    if ($code) { return @{ Ok = $false; Text = "Microsoft Defender could not update now (code $code)$day" } }
    return @{ Ok = $true; Text = "Microsoft Defender's signatures are up to date$day" }
}

# janos protect monthly: everything that keeps this PC's protection current, once a month. It changes signature lists
# only; Windows' own updates need your yes and an administrator, so a notice says when some are waiting.
function Invoke-ProtectMonthly {
    param([switch]$Quiet)
    $name = (Get-Date).ToString('MMMM yyyy', [Globalization.CultureInfo]::GetCultureInfo('en-US'))
    Write-ProtectPhase 'list' "JanOS Protect's list"
    $rules = Invoke-ProtectRulesUpdate
    Write-ProtectItem $(if ($rules.State -eq 'failed') { 'warn' } elseif ($rules.State -eq 'nokey') { 'info' } else { 'ok' }) "JanOS Protect's list" ($rules.Text -replace '^signatures: ', '')
    Write-ProtectPhase 'defender' "Microsoft Defender's signatures"
    if ($script:DryRunMode) { $def = @{ Ok = $true; Text = 'not updated (dry run)' } } else { $def = Update-DefenderSignatures }
    Write-ProtectItem $(if ($def.Ok) { 'ok' } else { 'warn' }) 'Microsoft Defender' $def.Text
    Write-ProtectPhase 'windows' 'Windows security updates'
    $waiting = $null
    try { $waiting = @(Find-WindowsUpdates) } catch { Write-Verbose $_.Exception.Message }
    $win = $(if ($null -eq $waiting) { 'Windows Update did not answer' } elseif ($waiting.Count) { "$($waiting.Count) waiting: open Windows Update to install" } else { 'nothing is waiting' })
    Write-ProtectItem $(if ($null -eq $waiting -or $waiting.Count) { 'warn' } else { 'ok' }) 'Windows Update' $win
    $line = "monthly update, ${name}: $($rules.Text); $($def.Text); Windows Update: $win"
    Write-Host "  $line"
    $good = $rules.State -ne 'failed' -and $def.Ok
    if (-not $script:DryRunMode) {
        Write-ProtectLog $line
        Write-ProtectAudit 'monthly update' '' '' $line
        $state = Read-State $UserStateFile
        $state['ProtectMonthlyLast'] = (Get-Date).ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
        Save-State $state $UserStateFile
        if ($Quiet) {
            if ($waiting -and $waiting.Count) { [void](Show-JanOSToast 'Windows updates are waiting' "$($waiting.Count) update(s) for Windows. Click to see and install them.") }
            [void](Show-JanOSToast "JanOS Protect: $name security update" $(if ($good) { 'Done. This PC has the newest protection lists.' } else { "Not everything could be updated: $(if ($rules.State -eq 'failed') { $rules.Text } else { $def.Text })" }))
        }
    }
    Write-ProtectDone $(if ($good) { 'ok' } else { 'warn' }) "$name security update" $(if (-not $good) { 'Not everything could be updated' } elseif ($waiting -and $waiting.Count) { 'Lists updated; Windows has updates waiting' } else { 'Everything is up to date' })
    return $(if ($good) { 0 } else { 1 })
}
