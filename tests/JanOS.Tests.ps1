# Pester 5 tests for JanOS's own logic. They change nothing on the PC: every JanOS folder points to a temporary one.
# Run: Invoke-Pester .\tests
BeforeAll {
    $script:Root = Split-Path -Parent $PSScriptRoot
    $script:Temp = Join-Path ([IO.Path]::GetTempPath()) ('janos-tests-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force (Join-Path $Temp 'local'), (Join-Path $Temp 'roaming') | Out-Null
    $script:SavedEnv = @{ LOCALAPPDATA = $env:LOCALAPPDATA; APPDATA = $env:APPDATA }
    $env:LOCALAPPDATA = Join-Path $Temp 'local'
    $env:APPDATA = Join-Path $Temp 'roaming'
    . (Join-Path $Root 'src\common.ps1')
    . (Join-Path $Root 'src\images.ps1')
    . (Join-Path $Root 'src\features.ps1')
    . (Join-Path $Root 'src\protect.ps1')
    $ErrorActionPreference = 'Continue'
}

AfterAll {
    $env:LOCALAPPDATA = $SavedEnv.LOCALAPPDATA
    $env:APPDATA = $SavedEnv.APPDATA
    Remove-Item -LiteralPath $Temp -Recurse -Force -ErrorAction SilentlyContinue
}

Describe 'state files' {
    It 'keeps values through save and read' {
        $f = Join-Path $Temp 'state.json'
        Save-State @{ Look = 'Tahoe'; Count = 3; List = @('a', 'b') } $f
        $s = Read-State $f
        $s['Look'] | Should -Be 'Tahoe'
        $s['Count'] | Should -Be 3
        @($s['List']) | Should -Be @('a', 'b')
    }
    It 'reads the names of earlier versions under the new ones' {
        $f = Join-Path $Temp 'old.json'
        $old = "$($DesktopName)SettingsBefore"
        Set-Content -LiteralPath $f -Value ('{"' + $old + '":{"liquid_glass":"0"},"' + $DesktopName + 'InstalledByJanOS":true,"Skips":["' + $DesktopName + '","Icons"]}') -Encoding UTF8
        $s = Read-State $f
        $s.ContainsKey($old) | Should -BeFalse
        $s['DesktopSettingsBefore'].liquid_glass | Should -Be '0'
        $s['DesktopInstalledByJanOS'] | Should -BeTrue
        @($s['Skips']) | Should -Be @('Desktop', 'Icons')
    }
    It 'Save-Before keeps the first value' {
        $s = @{}
        Save-Before $s 'X' 1
        Save-Before $s 'X' 2
        $s['X'] | Should -Be 1
    }
}

Describe 'desktop settings file' {
    It 'sets, reads and removes keys, sorted, with a BOM' {
        Set-DesktopSettings @{ b = '2'; a = '1' }
        Get-DesktopSetting 'a' | Should -Be '1'
        Set-DesktopSettings @{ a = $null; c = '3' }
        Get-DesktopSetting 'a' | Should -BeNullOrEmpty
        [IO.File]::ReadAllLines($DesktopSettingsFile) | Should -Be @('b=2', 'c=3')
        $bytes = [IO.File]::ReadAllBytes($DesktopSettingsFile)
        $bytes[0..2] | Should -Be @(0xEF, 0xBB, 0xBF)
    }
}

Describe 'appearance by time of day' {
    It 'is light by day and dark by night' {
        $l = ConvertTo-TimeOfDay '07:00'; $d = ConvertTo-TimeOfDay '19:00'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '06:59') $l $d | Should -Be 'Dark'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '07:00') $l $d | Should -Be 'Light'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '18:59') $l $d | Should -Be 'Light'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '19:00') $l $d | Should -Be 'Dark'
    }
    It 'works when dark starts before light (night shift)' {
        $l = ConvertTo-TimeOfDay '20:00'; $d = ConvertTo-TimeOfDay '08:00'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '12:00') $l $d | Should -Be 'Dark'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '22:00') $l $d | Should -Be 'Light'
        Get-AppearanceForTime (ConvertTo-TimeOfDay '03:00') $l $d | Should -Be 'Light'
    }
    It 'refuses a time that is not HH:mm' {
        { ConvertTo-TimeOfDay '25:00' } | Should -Throw
        { ConvertTo-TimeOfDay '7pm' } | Should -Throw
        (ConvertTo-TimeOfDay '7:05').TotalMinutes | Should -Be 425
    }
}

Describe 'automatic look' {
    It 'is Fast only on battery' {
        Get-LookForPower $true $true | Should -Be 'Fast'
        Get-LookForPower $true $false | Should -Be 'Tahoe'
        Get-LookForPower $false $true | Should -Be 'Tahoe'
    }
}

Describe 'automatic look plugged in' {
    It 'goes back to the look you had, not always Tahoe' {
        Get-LookForPower $true $false 'GoldenGate' | Should -Be 'GoldenGate'
        Get-LookForPower $true $true 'GoldenGate' | Should -Be 'Fast'
        Get-LookForPower $false $false '' | Should -Be 'Tahoe'
        Get-LookForPower $true $false 'Fast' | Should -Be 'Tahoe'
    }
}

Describe 'versions' {
    It 'compares release versions' {
        Test-NewerVersion '1.2.0' '1.1.0' | Should -BeTrue
        Test-NewerVersion '1.10.0' '1.9.0' | Should -BeTrue
        Test-NewerVersion '1.1.0' '1.1.0' | Should -BeFalse
        Test-NewerVersion '1.0.9' '1.1.0' | Should -BeFalse
    }
}

Describe 'Mac shortcuts' {
    It 'adds only what is missing and keeps the user''s own remaps' {
        $existing = @(
            [pscustomobject]@{ originalKeys = '18;67'; newRemapKeys = '17;67' },
            [pscustomobject]@{ originalKeys = '18;70'; newRemapKeys = '91;70' }   # the user's own Alt+F
        )
        $r = Merge-KeyRemaps $existing $MacShortcuts
        $r.List.Count | Should -Be $MacShortcuts.Count
        $r.Added | Should -Not -Contain '18;67'
        $r.Added | Should -Not -Contain '18;70'
        ($r.List | Where-Object originalKeys -eq '18;70').newRemapKeys | Should -Be '91;70'
        $left = Remove-KeyRemaps $r.List $r.Added $MacShortcuts
        @($left).Count | Should -Be 2
    }
    It 'works with an empty PowerToys list' {
        $r = Merge-KeyRemaps @() $MacShortcuts
        @($r.Added).Count | Should -Be $MacShortcuts.Count
    }
}

Describe 'JanOS Protect' {
    It 'the signature list in the repository is valid and has the test file' {
        $rules = ConvertFrom-ProtectRules ([IO.File]::ReadAllText((Join-Path $Root 'rules\protect-rules.json')))
        $rules.Version | Should -BeOfType [version]
        $f = Join-Path $Temp $ProtectTestName
        [IO.File]::WriteAllText($f, $ProtectTestText, (New-Object Text.ASCIIEncoding))
        (Get-ProtectVerdict $f $rules).Why | Should -Be 'JanOS.Protect.TestFile'
    }
    It 'refuses a malformed list' {
        { ConvertFrom-ProtectRules '{"version":"1.0","signatures":[{"name":"x","sha256":"nothex"}]}' } | Should -Throw
        { ConvertFrom-ProtectRules '{"signatures":[]}' } | Should -Throw
    }
    It 'does not read files that cannot run' {
        $f = Join-Path $Temp 'notes.txt'
        [IO.File]::WriteAllText($f, $ProtectTestText, (New-Object Text.ASCIIEncoding))
        (Get-ProtectVerdict $f (ConvertFrom-ProtectRules ([IO.File]::ReadAllText((Join-Path $Root 'rules\protect-rules.json'))))).Kind | Should -Be 'skipped'
    }
    It 'warns about disguised programs' {
        Get-SuspiciousReason 'C:\x\invoice.pdf.exe' | Should -Not -BeNullOrEmpty
        Get-SuspiciousReason ('C:\x\photo' + [char]0x202E + 'gpj.exe') | Should -Not -BeNullOrEmpty
        Get-SuspiciousReason 'C:\S\tool.exe' 'C:\S' | Should -Not -BeNullOrEmpty
        Get-SuspiciousReason 'C:\x\setup.exe' | Should -BeNullOrEmpty
        Get-SuspiciousReason 'C:\x\report.pdf' | Should -BeNullOrEmpty
    }
}

Describe 'files' {
    It 'makes a valid boot logo' {
        $f = Join-Path $Temp 'logo.bmp'
        New-BootBmp -Source (Join-Path $Root 'assets\boot-logo.png') -Kind builtin -Path $f -ScreenWidth 1280 -ScreenHeight 720
        Test-BootBmp $f | Should -BeTrue
    }
    It 'knows a WAV file' {
        $wav = Join-Path $Temp 'a.wav'
        $bytes = [Text.Encoding]::ASCII.GetBytes('RIFF') + [byte[]](36, 0, 0, 0) + [Text.Encoding]::ASCII.GetBytes('WAVE')
        [IO.File]::WriteAllBytes($wav, $bytes)
        Test-WavFile $wav | Should -BeTrue
        $txt = Join-Path $Temp 'b.wav'
        [IO.File]::WriteAllText($txt, 'not a sound at all')
        Test-WavFile $txt | Should -BeFalse
    }
}

Describe 'looks' {
    It 'every look sets the same keys, so switching leaves nothing behind' {
        $keys = @($Looks['Fast'].Keys | Sort-Object)
        foreach ($l in $Looks.Keys) { @($Looks[$l].Keys | Sort-Object) | Should -Be $keys }
    }
    It 'knows Golden Gate, Tahoe and Fast from the settings' {
        foreach ($l in 'GoldenGate', 'Tahoe', 'Fast') {
            Set-DesktopSettings $Looks[$l]
            Get-JanOSLook | Should -Be $l
        }
    }
}

Describe 'page watch' {
    It 'notes whether the text is on the page, or a fingerprint of the whole page' {
        Get-PageMark 'Price 10 - In stock now' 'in stock' | Should -Be 'True'
        Get-PageMark 'Price 10 - Sold out' 'in stock' | Should -Be 'False'
        Get-PageMark 'a b' '' | Should -Not -Be (Get-PageMark 'a c' '')
        Get-PageMark 'a b' '' | Should -Be (Get-PageMark 'a b' '')
    }
}

Describe 'notices for Notification Center' {
    It 'keeps each notice as one line, tabs and line breaks removed, and only the last 40 of many' {
        $file = Join-Path $UserDir 'notices.txt'
        Remove-Item -LiteralPath $file -ErrorAction SilentlyContinue
        Add-JanOSNotice 'JanOS Protect: be careful' "a`tb`r`nc"
        $line = @(Get-Content -LiteralPath $file)[0]
        ($line -split "`t").Count | Should -Be 5
        ($line -split "`t")[1] | Should -Be 'JanOS Protect'
        ($line -split "`t")[3] | Should -Be 'a b  c'
        ($line -split "`t")[4] | Should -Be 'settings:protect'
        1..61 | ForEach-Object { Add-JanOSNotice 'Windows updates installed' "$_" }
        $all = @(Get-Content -LiteralPath $file)
        $all.Count | Should -BeLessOrEqual 60
        ($all[-1] -split "`t")[3] | Should -Be '61'
        ($all[-1] -split "`t")[1] | Should -Be 'Windows Update'
    }
}

Describe 'privacy report' {
    It 'reads the times Windows notes and skips empty ones' {
        $t = Get-Date '2026-12-01 10:00'
        ConvertFrom-FileTimeValue $t.ToFileTime() | Should -Be $t
        ConvertFrom-FileTimeValue 0 | Should -BeNullOrEmpty
    }
}

Describe 'Protect rules' {
    BeforeAll {
        # what a rule with this body says about a text
        function Test-Rule([string]$Body, [string]$Data) { $r = ConvertFrom-YaraRules "rule t { $Body }"; [bool](Test-YaraTree $r[0].Condition $r[0].Strings $Data $Data.Length) }
    }

    It 'reads texts, bytes, regexes and conditions like YARA' {
        Test-Rule 'strings: $a = "Evil" condition: $a' 'so evil' | Should -BeFalse
        Test-Rule 'strings: $a = "Evil" nocase condition: $a' 'so evil' | Should -BeTrue
        Test-Rule 'strings: $a = "ab" wide condition: $a' "xa`0b`0" | Should -BeTrue
        Test-Rule 'strings: $a = "cat" fullword condition: $a' 'concatenate' | Should -BeFalse
        Test-Rule 'strings: $a = { 41 ?? 43 [1-2] ( 45 | 46 ) } condition: $a' 'xAbCddF' | Should -BeTrue
        Test-Rule 'strings: $a = { 4? 31 } condition: $a at 1' 'xA1' | Should -BeTrue
        Test-Rule 'strings: $a = /a[0-9]{3}z/i condition: #a > 1' 'A123z a456Z' | Should -BeTrue
        Test-Rule 'strings: $a = "1" $b = "2" $c = "3" condition: 2 of ($a, $b, $c)' '1..3' | Should -BeTrue
        Test-Rule 'strings: $a1 = "1" $a2 = "2" condition: all of ($a*) and not filesize > 1KB' '1..3' | Should -BeFalse
        Test-Rule 'condition: uint16(0) == 0x5A4D and (filesize < 10 or false)' 'MZ..' | Should -BeTrue
        Test-Rule 'condition: uint32(2) == 1' 'MZ' | Should -BeFalse
    }

    It 'refuses a list with a rule it does not understand' {
        { ConvertFrom-YaraRules 'rule a { condition: pe.is_dll() }' } | Should -Throw
        { ConvertFrom-YaraRules 'rule a { condition: $missing }' } | Should -Throw
        { ConvertFrom-YaraRules 'rule a { condition: true } nonsense' } | Should -Throw
        { ConvertFrom-ProtectRules '{"version":"1.0","signatures":[],"yara":["rule a { condition: }"]}' } | Should -Throw
    }

    It 'looks into archives, also one inside another, and stops at a zip bomb' {
        Add-Type -AssemblyName System.IO.Compression
        function New-Zip([hashtable]$Files) {
            $m = New-Object IO.MemoryStream
            $z = New-Object IO.Compression.ZipArchive $m, ([IO.Compression.ZipArchiveMode]::Create), $true
            foreach ($k in $Files.Keys) { $s = $z.CreateEntry($k).Open(); $s.Write($Files[$k], 0, $Files[$k].Length); $s.Dispose() }
            $z.Dispose()
            return , $m.ToArray()
        }
        $rules = ConvertFrom-ProtectRules ([IO.File]::ReadAllText((Join-Path $Root 'rules\protect-rules.json')))
        $sample = [Text.Encoding]::ASCII.GetBytes((@('JANOS', 'PROTECT', 'SYNTHETIC', 'SAMPLE', '1') -join '-'))
        $f = Join-Path $Temp 'archive.zip'
        [IO.File]::WriteAllBytes($f, (New-Zip @{ 'readme.txt' = $sample; 'ok.cmd' = [byte[]](1, 2, 3) }))
        (Get-ProtectVerdict $f $rules).Kind | Should -Be 'clean'
        [IO.File]::WriteAllBytes($f, (New-Zip @{ 'inner.zip' = (New-Zip @{ 'a.cmd' = $sample }) }))
        (Get-ProtectVerdict $f $rules).Kind | Should -Be 'malware'
        [IO.File]::WriteAllBytes($f, (New-Zip @{ 'zeros.exe' = (New-Object byte[] 30MB) }))
        $v = Get-ProtectVerdict $f $rules
        $v.Kind | Should -Be 'suspicious'
        $v.Why | Should -Match 'zip bomb'
        [IO.File]::WriteAllText($f, 'this is not a zip')
        (Get-ProtectVerdict $f $rules).Kind | Should -Be 'clean'
    }

    It 'knows who signed a program' {
        (Get-ProtectTrust (Join-Path $env:SystemRoot 'System32\notepad.exe')).Level | Should -Be 'trusted'
        $f = Join-Path $Temp 'unsigned.exe'
        [IO.File]::WriteAllText($f, 'MZ')
        (Get-ProtectTrust $f).Level | Should -Be 'unsigned'
        Set-Content -LiteralPath $f -Stream 'Zone.Identifier' -Value "[ZoneTransfer]`r`nZoneId=3"
        (Get-ProtectTrust $f).FromInternet | Should -BeTrue
        (Get-ProtectVerdict $f (ConvertFrom-ProtectRules '{"version":"1.0","signatures":[]}')).Trust | Should -Be 'unsigned'
    }
}

Describe 'Protect quarantine' {
    BeforeAll { function Show-JanOSToast { return $true } }

    It 'moves a bad file away, locked, and puts it back the same' {
        function Show-JanOSToast { return $true }
        $rules = ConvertFrom-ProtectRules ([IO.File]::ReadAllText((Join-Path $Root 'rules\protect-rules.json')))
        $f = Join-Path $Temp 'q1.cmd'
        [IO.File]::WriteAllText($f, $ProtectTestText, (New-Object Text.ASCIIEncoding))
        $hash = Get-FileSha256 $f
        Invoke-ProtectFile $f $rules | Should -Be 'blocked'
        Test-Path -LiteralPath $f | Should -BeFalse
        $q = @(Get-ProtectQuarantine)
        $q.Count | Should -Be 1
        $q[0].sha256 | Should -Be $hash
        $q[0].from | Should -Be $f
        $data = Join-Path $ProtectVault "$($q[0].id).quarantined"
        @((Get-Item -LiteralPath $data).GetAccessControl().Access | Where-Object { $_.AccessControlType -eq 'Deny' }).Count | Should -Be 1
        Restore-ProtectQuarantine $q[0].id | Should -Be $f
        Get-FileSha256 $f | Should -Be $hash
        @((Get-Item -LiteralPath $f).GetAccessControl().Access | Where-Object { $_.AccessControlType -eq 'Deny' }).Count | Should -Be 0
        @(Get-ProtectQuarantine).Count | Should -Be 0
        Invoke-ProtectFile $f $rules | Should -Be 'clean' -Because 'a file put back is allowed'
        Remove-Item -LiteralPath $ProtectAllowFile
    }

    It 'does not overwrite, does not put back a changed file, and deletes only what is asked' {
        $f = Join-Path $Temp 'q2.txt'
        [IO.File]::WriteAllText($f, 'one')
        $id = Add-ProtectQuarantine $f 'test'
        [IO.File]::WriteAllText($f, 'another')
        $to = Restore-ProtectQuarantine $id
        $to | Should -Be (Join-Path $Temp 'q2 (2).txt')
        [IO.File]::ReadAllText($f) | Should -Be 'another'
        $id = Add-ProtectQuarantine $f 'test'
        [IO.File]::AppendAllText((Join-Path $ProtectVault "$id.quarantined"), 'x')
        { Restore-ProtectQuarantine $id } | Should -Throw
        @(Get-ProtectQuarantine).Count | Should -Be 1
        { Remove-ProtectQuarantine '..\..\state' } | Should -Throw
        Remove-ProtectQuarantine $id
        @(Get-ProtectQuarantine).Count | Should -Be 0
        Remove-Item -LiteralPath $ProtectAllowFile
    }

    It 'writes everything down, and sees when a line was changed or removed' {
        Write-ProtectAudit 'test' 'C:\a.exe' '' 'one'
        Write-ProtectAudit 'test' 'C:\b.exe' '' 'two'
        Write-ProtectAudit 'test' 'C:\c.exe' '' 'three'
        $text = [IO.File]::ReadAllText($ProtectAudit)
        $text | Should -Match '"action":"quarantined"'
        $text | Should -Match '"action":"deleted"'
        (Get-Item -LiteralPath $ProtectAudit).IsReadOnly | Should -BeTrue
        (Test-ProtectAudit).Ok | Should -BeTrue
        (Get-Item -LiteralPath $ProtectAudit).IsReadOnly = $false
        [IO.File]::WriteAllText($ProtectAudit, $text.Replace('b.exe', 'x.exe'))
        (Test-ProtectAudit).Ok | Should -BeFalse
        [IO.File]::WriteAllLines($ProtectAudit, [string[]]@($text.TrimEnd() -split "`n" | Where-Object { $_ -notmatch 'b\.exe' }))
        (Test-ProtectAudit).Ok | Should -BeFalse
        [IO.File]::WriteAllText($ProtectAudit, $text)
        (Test-ProtectAudit).Ok | Should -BeTrue
    }
}

Describe 'Protect updates' {
    BeforeAll {
        # keys that live only in memory, for these tests
        $script:Key = New-Object Security.Cryptography.ECDsaCng 256
        $script:Key.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
        $script:TestPublic = $script:Key.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
        function Get-Signed([string]$Json, $With = $script:Key) { "janos-protect-signature-v1`n$([Convert]::ToBase64String($With.SignData((Get-ProtectSignedBytes $Json))))`n" }
        function Get-TestList([string]$Version) { [IO.File]::ReadAllText((Join-Path $Root 'rules\protect-rules.json')) -replace '"version": "[^"]+"', "`"version`": `"$Version`"" }
    }

    It 'accepts only a list signed with the right key' {
        $json = Get-TestList '2030.1.1'
        $sig = Get-Signed $json
        Test-ProtectSignature $json $sig $TestPublic | Should -BeTrue
        Test-ProtectSignature $json.Replace("`r`n", "`n").Replace("`n", "`r`n") $sig $TestPublic | Should -BeTrue -Because 'line ends do not count'
        Test-ProtectSignature $json.Replace('EICAR', 'OTHER') $sig $TestPublic | Should -BeFalse
        $other = New-Object Security.Cryptography.ECDsaCng 256
        $other.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
        Test-ProtectSignature $json (Get-Signed $json $other) $TestPublic | Should -BeFalse
        Test-ProtectSignature $json '' $TestPublic | Should -BeFalse
        Test-ProtectSignature $json "janos-protect-signature-v1`nnot base64!" $TestPublic | Should -BeFalse
        Test-ProtectSignature $json $sig $null | Should -BeFalse
    }

    It 'updates, refuses an old or a bad one, and rolls back when the swap goes wrong' {
        function Get-ProtectPublicKey { return , $script:TestPublic }
        $have = (Get-ProtectRules).Version
        $one = Get-TestList '2030.1.1'
        [void](Install-ProtectBundle $one (Get-Signed $one) $have)
        (Get-ProtectRules).Version | Should -Be ([version]'2030.1.1')
        { Install-ProtectBundle $one (Get-Signed $one) ([version]'2030.1.1') } | Should -Throw
        $two = Get-TestList '2030.2.1'
        { Install-ProtectBundle $two (Get-Signed $one) ([version]'2030.1.1') } | Should -Throw
        $useless = '{"version":"2030.3.1","signatures":[]}'
        { Install-ProtectBundle $useless (Get-Signed $useless) ([version]'2030.1.1') } | Should -Throw
        (Get-ProtectRules).Version | Should -Be ([version]'2030.1.1')
        # the disk writes something else than what came
        { Install-ProtectBundle $two (Get-Signed $two) ([version]'2030.1.1') { [IO.File]::AppendAllText($ProtectRulesFile, 'broken') } } | Should -Throw
        (Read-SignedRules $ProtectRulesFile $TestPublic).Version | Should -Be ([version]'2030.1.1')
        Test-Path -LiteralPath (Join-Path $ProtectDir 'rules.new.json') | Should -BeFalse
        [void](Install-ProtectBundle $two (Get-Signed $two) ([version]'2030.1.1'))
        (Get-ProtectRules).Version | Should -Be ([version]'2030.2.1')
        # damaged later: the one before it is used
        [IO.File]::AppendAllText($ProtectRulesFile, 'broken')
        (Get-ProtectRules).Version | Should -Be ([version]'2030.1.1')
        [IO.File]::ReadAllText($ProtectAudit) | Should -Match 'update rolled back'
        Remove-Item -Path (Join-Path $ProtectDir 'rules*.json*')
    }

    It 'reads a feed, and changes nothing in a dry run' {
        function Get-ProtectPublicKey { return , $script:TestPublic }
        $json = Get-TestList '2031.1.1'
        $served = @{ json = $json; sig = Get-Signed $json }
        $read = { param($Url) if ($Url.EndsWith('.sig')) { $served.sig } else { $served.json } }
        $script:DryRunMode = $true
        try { (Invoke-ProtectRulesUpdate $read).State | Should -Be 'current' } finally { $script:DryRunMode = $false }
        Test-Path -LiteralPath $ProtectRulesFile | Should -BeFalse
        (Invoke-ProtectRulesUpdate $read).State | Should -Be 'updated'
        (Invoke-ProtectRulesUpdate $read).State | Should -Be 'current'
        (Invoke-ProtectRulesUpdate { throw 'no internet' }).State | Should -Be 'failed'
        Remove-Item -Path (Join-Path $ProtectDir 'rules*.json*')
        Set-ProtectFeed 'http://example.com/list.json' | Should -Be 1
        function Get-ProtectPublicKey { return $null }
        (Invoke-ProtectRulesUpdate $read).State | Should -Be 'nokey'
    }

    It 'has a task for every month that Windows can read' {
        $x = [xml](Get-ProtectMonthlyXml)
        @($x.Task.Triggers.CalendarTrigger.ScheduleByMonth.Months.ChildNodes).Count | Should -Be 12
        $x.Task.Triggers.CalendarTrigger.ScheduleByMonth.DaysOfMonth.Day | Should -Be '15'
        $x.Task.Actions.Exec.Arguments | Should -Match 'protect monthly -Quiet$'
        $x.Task.Principals.Principal.RunLevel | Should -Be 'LeastPrivilege'
        $x.OuterXml | Should -Not -Match '\{[A-Z]+\}'
    }
}

Describe 'native shield' {
    It 'moves a known file to the Recycle Bin and warns about a disguised program' {
        if (-not (Get-CSharpCompiler)) { Set-ItResult -Skipped -Because 'no C# compiler of .NET Framework 4'; return }
        $exe = Join-Path $Temp 'JanOSProtect.exe'
        $w = Join-Path $Temp 'watched'
        $pd = Join-Path $Temp 'protect'
        New-Item -ItemType Directory -Force $w, $pd | Out-Null
        & (Get-CSharpCompiler) /nologo /target:winexe "/out:$exe" /reference:Microsoft.VisualBasic.dll /reference:System.IO.Compression.dll (Join-Path $Root 'src\JanOSProtect.cs') | Out-Null
        $LASTEXITCODE | Should -Be 0
        $p = Start-Process $exe -ArgumentList ('"{0}"' -f $pd), ('"{0}"' -f (Join-Path $Root 'rules\protect-rules.json')), '-watch', ('"{0}"' -f $w) -PassThru
        $logFile = Join-Path $pd 'protect.log'
        try {
            # waits for the watcher instead of guessing how long it takes: a busy test machine can be several times
            # slower than a PC (about 2-3 s there for the steps below)
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while (-not (Test-Path $logFile) -and $sw.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Milliseconds 100 }
            Start-Sleep 2
            [IO.File]::WriteAllText((Join-Path $w $ProtectTestName), $ProtectTestText)
            Set-Content (Join-Path $w 'invoice.pdf.exe') 'x'
            Set-Content (Join-Path $w 'setup.exe') 'y'
            $sw.Restart()
            $log = ''
            while ($sw.Elapsed.TotalSeconds -lt 30) {
                $log = [string](Get-Content $logFile -Raw -ErrorAction SilentlyContinue)
                if (-not (Test-Path (Join-Path $w $ProtectTestName)) -and $log -match 'BLOCKED JanOS.Protect.TestFile' -and $log -match 'SUSPICIOUS .*invoice.pdf.exe') { break }
                Start-Sleep -Milliseconds 200
            }
            Test-Path (Join-Path $w $ProtectTestName) | Should -BeFalse
            Test-Path (Join-Path $w 'setup.exe') | Should -BeTrue
            $log | Should -Match 'BLOCKED JanOS.Protect.TestFile'
            $log | Should -Match 'SUSPICIOUS .*invoice.pdf.exe'
        } finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    }

    It 'sees what a file really is, listens to Defender, and leaves an allowed file alone' {
        if (-not (Get-CSharpCompiler)) { Set-ItResult -Skipped -Because 'no C# compiler of .NET Framework 4'; return }
        $exe = Join-Path $Temp 'JanOSProtect2.exe'
        $d = Join-Path $Temp 'look'
        $pd = Join-Path $Temp 'protect2'
        New-Item -ItemType Directory -Force $d, $pd | Out-Null
        & (Get-CSharpCompiler) /nologo /target:winexe "/out:$exe" /reference:Microsoft.VisualBasic.dll /reference:System.IO.Compression.dll (Join-Path $Root 'src\JanOSProtect.cs') | Out-Null
        # stands in for Microsoft Defender's scanner: it dislikes files with "bad" in their name
        $def = Join-Path $Temp 'defender.cmd'
        Set-Content $def "@echo off`r`necho %* | %SystemRoot%\System32\find.exe `"bad`" >nul`r`nif errorlevel 1 exit /b 0`r`necho Threat                  : Test:Win32/Pretend`r`nexit /b 2" -Encoding ASCII
        function Look($name, $def = 'none') {
            $i = New-Object Diagnostics.ProcessStartInfo $exe, ('"{0}" "{1}" -defender "{2}" -check "{3}"' -f $pd, (Join-Path $Root 'rules\protect-rules.json'), $def, (Join-Path $d $name))
            $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true
            $p = [Diagnostics.Process]::Start($i); $o = $p.StandardOutput.ReadToEnd(); $p.WaitForExit(); $o.Trim()
        }
        Copy-Item $exe (Join-Path $d 'letter.pdf')
        Set-Content (Join-Path $d 'plain.pdf') 'MZ is not enough to be a program'
        Look 'letter.pdf' | Should -Match '^suspicious\tit is a program'
        Look 'plain.pdf' | Should -Match '^clean'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        New-Item -ItemType Directory (Join-Path $Temp 'zipped') | Out-Null
        Set-Content (Join-Path $Temp 'zipped\invoice.pdf.exe') 'x'
        [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $Temp 'zipped'), (Join-Path $d 'papers.zip'))
        Look 'papers.zip' | Should -Match '^suspicious\t.*invoice.pdf.exe'
        # a script from the internet that runs more from the internet; the same one written here is the user's own
        $line = 'ie' + 'x (ir' + 'm https://example.invalid/a)'
        Set-Content (Join-Path $d 'mine.ps1') $line
        Set-Content (Join-Path $d 'got.ps1') $line
        Set-Content (Join-Path $d 'got.ps1') "[ZoneTransfer]`r`nZoneId=3" -Stream Zone.Identifier
        Look 'mine.ps1' | Should -Match '^clean'
        Look 'got.ps1' | Should -Match '^suspicious\ta script that runs something straight from the internet'
        Set-Content (Join-Path $d 'bad.exe') 'z'
        Set-Content (Join-Path $d 'good.exe') 'y'
        Look 'good.exe' $def | Should -Match '^clean'
        Look 'bad.exe' $def | Should -Match '^malware\tTest:Win32/Pretend, Microsoft Defender'
        Set-Content (Join-Path $pd 'allowed.txt') ((Get-FileHash (Join-Path $d 'bad.exe')).Hash + ' bad.exe')
        Look 'bad.exe' $def | Should -Match '^allowed'
        Look 'nothing.exe' | Should -Match '^missing'
    }

    It 'hears at once about a new sign-in program and a changed hosts file' {
        if (-not (Get-CSharpCompiler)) { Set-ItResult -Skipped -Because 'no C# compiler of .NET Framework 4'; return }
        $exe = Join-Path $Temp 'JanOSProtect3.exe'
        $w = Join-Path $Temp 'watched3'
        $pd = Join-Path $Temp 'protect3'
        $hosts = Join-Path $Temp 'hosts-test'
        $key = 'Software\JanOSProtectTest' + $PID
        New-Item -ItemType Directory -Force $w, $pd | Out-Null
        Set-Content $hosts '127.0.0.1 localhost'
        New-Item "HKCU:\$key" -Force | Out-Null
        Set-ItemProperty "HKCU:\$key" 'Known' '"C:\Apps\Known 1.2\known.exe" /quiet'
        & (Get-CSharpCompiler) /nologo /target:winexe /optimize+ "/out:$exe" /reference:Microsoft.VisualBasic.dll /reference:System.IO.Compression.dll (Join-Path $Root 'src\JanOSProtect.cs') | Out-Null
        $logFile = Join-Path $pd 'protect.log'
        $p = Start-Process $exe -ArgumentList ('"{0}"' -f $pd), ('"{0}"' -f (Join-Path $Root 'rules\protect-rules.json')), '-watch', ('"{0}"' -f $w), '-signin', $key, '-hosts', ('"{0}"' -f $hosts) -PassThru
        try {
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while (-not ([string](Get-Content $logFile -Raw -ErrorAction SilentlyContinue) -match 'watch started') -and $sw.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Milliseconds 100 }
            Start-Sleep -Milliseconds 500
            Set-ItemProperty "HKCU:\$key" 'Known' '"C:\Apps\Known 1.3\known.exe" /quiet'
            Set-ItemProperty "HKCU:\$key" 'Stranger' 'C:\Apps\stranger.exe'
            Set-Content $hosts "127.0.0.1 localhost`r`n10.0.0.9 www.example.com`r`n127.0.0.1 my.test"
            $sw.Restart()
            $log = ''
            while ($sw.Elapsed.TotalSeconds -lt 30) {
                $log = [string](Get-Content $logFile -Raw -ErrorAction SilentlyContinue)
                if ($log -match 'Stranger' -and $log -match 'hosts file changed') { break }
                Start-Sleep -Milliseconds 200
            }
            # its name is still taken after it gave memory back: no second shield, and JanOS Settings sees it
            $m = $null
            [Threading.Mutex]::TryOpenExisting('Local\JanOSProtectTest', [ref]$m) | Should -BeTrue
            $m.Dispose()
            $log | Should -Match "new sign-in program 'Stranger'"
            $log | Should -Not -Match "new sign-in program 'Known'"
            $log | Should -Match 'hosts file changed : www.example.com > 10.0.0.9'
            $log | Should -Not -Match 'my.test'
            # asleep between events
            $p.Refresh(); $cpu = $p.TotalProcessorTime.TotalMilliseconds
            Start-Sleep 2
            $p.Refresh(); $p.TotalProcessorTime.TotalMilliseconds - $cpu | Should -BeLessThan 40
        } finally {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            Remove-Item "HKCU:\$key" -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'script shield' {
    It 'does what the native one does: files, Defender, sign-in programs, the hosts file, and sleeps in between' {
        $w = Join-Path $Temp 'watched4'
        $hosts = Join-Path $Temp 'hosts-test4'
        $key = 'Software\JanOSProtectScript' + $PID
        $name = 'JanOSProtectScript' + $PID
        New-Item -ItemType Directory -Force $w, (Join-Path $Temp 'local4'), (Join-Path $Temp 'roaming4') | Out-Null
        Set-Content $hosts '127.0.0.1 localhost'
        New-Item "HKCU:\$key" -Force | Out-Null
        Set-ItemProperty "HKCU:\$key" 'Known' '"C:\Apps\Known 1.2\known.exe" /quiet'
        # stands in for Microsoft Defender's scanner: it dislikes files with "bad" in their name
        $def = Join-Path $Temp 'defender4.cmd'
        Set-Content $def "@echo off`r`necho %* | %SystemRoot%\System32\find.exe `"bad`" >nul`r`nif errorlevel 1 exit /b 0`r`necho Threat                  : Test:Win32/Pretend`r`nexit /b 2" -Encoding ASCII
        $run = Join-Path $Temp 'script-shield.ps1'
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        Set-Content $run -Encoding UTF8 -Value @"
`$env:LOCALAPPDATA = '$(Join-Path $Temp 'local4')'; `$env:APPDATA = '$(Join-Path $Temp 'roaming4')'
. '$Root\src\common.ps1'; . '$Root\src\features.ps1'; . '$Root\src\protect.ps1'
function Show-JanOSToast { return `$true }
Invoke-ProtectWatch -Folders '$w' -Places @(@{ Who = 'test'; Hive = 'HKEY_USERS'; Key = '$sid\$key' }) -HostsFile '$hosts' -Scanner '$def' -Name '$name' -Longest 4
"@
        $logFile = Join-Path $Temp 'local4\JanOS\protect\protect.log'
        $read = { [string](Get-Content $logFile -Raw -ErrorAction SilentlyContinue) }
        $p = Start-Process powershell.exe -ArgumentList '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $run) -WindowStyle Hidden -PassThru
        try {
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while (-not (Test-Path (Join-Path $Temp 'local4\JanOS\protect\signin.txt')) -and $sw.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 200 }
            & $read | Should -Match 'watch started \(script\)'
            $m = $null
            [Threading.Mutex]::TryOpenExisting("Local\$name", [ref]$m) | Should -BeTrue       # how JanOS Settings sees it
            $m.Dispose()
            Start-Sleep 1
            [IO.File]::WriteAllText((Join-Path $w $ProtectTestName), $ProtectTestText)
            Set-Content (Join-Path $w 'invoice.pdf.exe') 'x'
            Set-Content (Join-Path $w 'setup.exe') 'y'
            Copy-Item (Join-Path $env:SystemRoot 'System32\find.exe') (Join-Path $w 'letter.pdf')
            Set-Content (Join-Path $w 'bad.zip') 'z'
            Set-Content (Join-Path $w 'bad.zip') "[ZoneTransfer]`r`nZoneId=3" -Stream Zone.Identifier
            Set-ItemProperty "HKCU:\$key" 'Known' '"C:\Apps\Known 1.3\known.exe" /quiet'
            Set-ItemProperty "HKCU:\$key" 'Stranger' 'C:\Apps\stranger.exe'
            Set-Content $hosts "127.0.0.1 localhost`r`n10.0.0.9 www.example.com`r`n127.0.0.1 my.test"
            $all = 'BLOCKED JanOS.Protect.TestFile', 'BLOCKED Test:Win32/Pretend, Microsoft Defender', 'SUSPICIOUS .*invoice.pdf.exe', 'SUSPICIOUS it is a program.*letter.pdf', "new sign-in program 'Stranger'", 'hosts file changed : www.example.com > 10.0.0.9'
            $sw.Restart()
            while ($sw.Elapsed.TotalSeconds -lt 60) { $log = & $read; if (-not @($all | Where-Object { $log -notmatch $_ }).Count) { break }; Start-Sleep -Milliseconds 300 }
            foreach ($a in $all) { $log | Should -Match $a }
            $log | Should -Not -Match "program 'Known'|my.test|setup.exe|error on"
            Test-Path (Join-Path $w $ProtectTestName) | Should -BeFalse
            Test-Path (Join-Path $w 'bad.zip') | Should -BeFalse
            Test-Path (Join-Path $w 'setup.exe') | Should -BeTrue
            # asleep between events
            Start-Sleep 3
            $p.Refresh(); $cpu = $p.TotalProcessorTime.TotalMilliseconds
            Start-Sleep 3
            $p.Refresh(); $p.TotalProcessorTime.TotalMilliseconds - $cpu | Should -BeLessThan 200
        } finally {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            Remove-Item "HKCU:\$key" -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'sees what a file really is, and tells a script from the internet from your own' {
        $d = Join-Path $Temp 'look4'
        New-Item -ItemType Directory -Force $d | Out-Null
        $rules = Get-ProtectRules
        $look = { param($Name) Get-ProtectVerdict (Join-Path $d $Name) $rules @() @() }
        Copy-Item (Join-Path $env:SystemRoot 'System32\find.exe') (Join-Path $d 'letter.pdf')
        Set-Content (Join-Path $d 'plain.pdf') 'MZ is not enough to be a program'
        (& $look 'letter.pdf').Kind | Should -Be 'suspicious'
        (& $look 'plain.pdf').Kind | Should -Be 'skipped'
        $line = 'ie' + 'x (ir' + 'm https://example.invalid/a)'
        foreach ($n in 'mine.ps1', 'got.ps1', 'got.txt.reg') { Set-Content (Join-Path $d $n) $line }
        Set-Content (Join-Path $d 'wide.ps1') $line -Encoding Unicode
        foreach ($n in 'got.ps1', 'got.txt.reg', 'wide.ps1') { Set-Content (Join-Path $d $n) "[ZoneTransfer]`r`nZoneId=3" -Stream Zone.Identifier }
        (& $look 'mine.ps1').Kind | Should -Be 'clean'
        (& $look 'got.txt.reg').Kind | Should -Be 'clean'
        (& $look 'got.ps1').Why | Should -Match 'straight from the internet'
        (& $look 'wide.ps1').Why | Should -Match 'straight from the internet'
        # the same file, allowed by you
        (Get-ProtectVerdict (Join-Path $d 'letter.pdf') $rules @() @((Get-FileHash (Join-Path $d 'letter.pdf')).Hash)).Kind | Should -Be 'allowed'
    }

    It 'checks one file, and says so when nothing is wrong' {
        $f = Join-Path $Temp 'notes to check.txt'
        Set-Content $f 'hello'
        function Get-DefenderStatus { return [pscustomobject]@{ On = $true } }
        function Invoke-DefenderFileScan { return $null }
        Invoke-ProtectCheck $f | Should -Be 0
        function Invoke-DefenderFileScan { return 'Test:Win32/Pretend' }
        Invoke-ProtectCheck $f | Should -Be 3
        function Invoke-DefenderFileScan { throw 'no answer' }
        Invoke-ProtectCheck $f | Should -Be 0
        Invoke-ProtectCheck (Join-Path $Temp 'not there.txt') | Should -Be 1
    }

    It 'takes no for an answer when Windows refuses the native shield, until JanOS has a new one' {
        New-Item -ItemType Directory -Force (Split-Path $ProtectExe) | Out-Null
        try {
            Test-ProtectRefused | Should -BeFalse
            Set-Content $ProtectExe 'x'
            Set-ProtectRefused
            Test-ProtectRefused | Should -BeTrue
            Test-Path $ProtectExe | Should -BeFalse
            Build-ProtectWatcher | Should -BeFalse
            Test-Path $ProtectExe | Should -BeFalse
            Set-Content $ProtectRefusedFile 'the hash of another version'
            Test-ProtectRefused | Should -BeFalse
        } finally { Remove-Item $ProtectRefusedFile, $ProtectExe -Force -ErrorAction SilentlyContinue }
    }

    It 'the native shield uses a downloaded list only with a right signature' {
        if (-not (Get-CSharpCompiler)) { Set-ItResult -Skipped -Because 'no C# compiler of .NET Framework 4'; return }
        $exe = Join-Path $Temp 'JanOSProtect5.exe'
        $pd = Join-Path $Temp 'protect5'
        New-Item -ItemType Directory -Force $pd | Out-Null
        & (Get-CSharpCompiler) /nologo /target:winexe "/out:$exe" /reference:Microsoft.VisualBasic.dll /reference:System.IO.Compression.dll (Join-Path $Root 'src\JanOSProtect.cs') | Out-Null
        $file = Join-Path $pd 'hello.txt'
        Set-Content $file 'hello'
        $json = '{"version":"2099.1","signatures":[{"name":"Test.Signed","sha256":"' + (Get-FileHash $file).Hash + '"}]}'
        $list = Join-Path $pd 'rules.json'
        [IO.File]::WriteAllText($list, $json)
        $signer = New-Object Security.Cryptography.ECDsaCng 256
        $signer.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
        $keyFile = Join-Path $pd 'key.txt'
        Set-Content $keyFile "# a key for this test`r`n$([Convert]::ToBase64String($signer.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)))" -Encoding ASCII
        $look = {
            $i = New-Object Diagnostics.ProcessStartInfo $exe, ('"{0}" -key "{1}" -signed "{2}" "{3}" -defender none -check "{4}"' -f $pd, $keyFile, $list, (Join-Path $Root 'rules\protect-rules.json'), $file)
            $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true
            $p = [Diagnostics.Process]::Start($i); $o = $p.StandardOutput.ReadToEnd(); $p.WaitForExit(); $o.Trim()
        }
        & $look | Should -Match '^clean'                      # no signature at all
        $sig = [Convert]::ToBase64String($signer.SignData((Get-ProtectSignedBytes $json)))
        [IO.File]::WriteAllText("$list.sig", "janos-protect-signature-v1`n$sig`n")
        & $look | Should -Match '^malware\tTest.Signed'
        [IO.File]::WriteAllText($list, $json.Replace('Test.Signed', 'Test.Changed'))
        & $look | Should -Match '^clean'
    }
}

Describe 'speed settings' {
    It 'notes every value from before, and puts exactly those back' {
        $key = 'HKCU:\Software\JanOS-Tests-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
        try {
            New-Item -Path $key -Force | Out-Null
            Set-ItemProperty -Path $key -Name 'Had' -Value 7 -Type DWord
            # in this test's own scope: in Pester a $script: variable would not reach the code
            $OptimizeTweaks = @(
                @{ Path = $key; Name = 'Had'; Value = 0; Type = 'DWord'; Text = 'a' },
                @{ Path = "$key\New"; Name = 'HadNot'; Value = '1'; Type = 'String'; Text = 'b' })
            (& { $OptimizeTweaks }).Count | Should -Be 2
            Enable-Optimize
            Enable-Optimize        # an update runs it again: the values from before stay the first ones
            (Get-ItemProperty $key).Had | Should -Be 0
            (Get-ItemProperty "$key\New").HadNot | Should -Be '1'
            (Read-State $UserStateFile)['OptimizeStart'] | Should -Match 'GB of memory in use, \d+ processes'
            Set-Optimize 'off' | Out-Null
            (Get-ItemProperty $key).Had | Should -Be 7
            (Get-ItemProperty "$key\New").PSObject.Properties.Name | Should -Not -Contain 'HadNot'
            $s = Read-State $UserStateFile
            $s['Optimize'] | Should -BeNullOrEmpty
            $s['OptimizeOff'] | Should -BeTrue          # the next update of JanOS leaves it off
        } finally { Remove-Item $key -Recurse -Force -ErrorAction SilentlyContinue }
    }

    It 'changes only settings of your account, never Defender, updates or services' {
        foreach ($t in $OptimizeTweaks) {
            $t.Path | Should -Match '^HKCU:\\'
            "$($t.Path)$($t.Name)" | Should -Not -Match 'Defender|WindowsUpdate|Services|Policies'
        }
    }
}

Describe 'uninstall' {
    It 'takes the PIN and the face of the lock screen with it, and nothing else' {
        $m = Join-Path $UserDir 'models'
        New-Item -ItemType Directory -Force $m | Out-Null
        Set-Content (Join-Path $UserDir 'lock.dat') 'x'
        Set-Content (Join-Path $m 'face.onnx') 'x'
        Set-Content (Join-Path $UserDir 'desktop-mine.txt') 'x'
        $script:DryRunMode = $true
        try { Remove-LockScreenData } finally { $script:DryRunMode = $false }
        Test-Path (Join-Path $UserDir 'lock.dat') | Should -BeTrue
        Remove-LockScreenData
        Test-Path (Join-Path $UserDir 'lock.dat') | Should -BeFalse
        Test-Path $m | Should -BeFalse
        Test-Path (Join-Path $UserDir 'desktop-mine.txt') | Should -BeTrue
    }
}

Describe 'installer on a clean PC' {
    It 'gives Windows 10 JanOS Desktop, and Windows 11 the Mac desktop' {
        foreach ($case in @{ Build = '19045'; Has = 'install JanOS Desktop'; Not = 'install the Mac desktop' }, @{ Build = '22631'; Has = 'install the Mac desktop'; Not = 'install JanOS Desktop' }) {
            $env:JANOS_TEST_BUILD = $case.Build
            # folders of its own: what other tests chose (speed settings off) is not a clean PC
            $was = $env:LOCALAPPDATA, $env:APPDATA
            $env:LOCALAPPDATA = Join-Path $Temp "clean$($case.Build)\local"
            $env:APPDATA = Join-Path $Temp "clean$($case.Build)\roaming"
            New-Item -ItemType Directory -Force $env:LOCALAPPDATA, $env:APPDATA | Out-Null
            try { $out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root 'src\install.ps1') -DryRun -Yes -Language en 2>&1 | Out-String } finally { $env:JANOS_TEST_BUILD = $null; $env:LOCALAPPDATA, $env:APPDATA = $was }
            $LASTEXITCODE | Should -Be 0 -Because $out
            $plan = $out.Substring($out.IndexOf('JanOS will'))
            $plan | Should -Match $case.Has
            $plan | Should -Not -Match $case.Not
            $plan | Should -Match 'make Windows lighter'
        }
    }
}

Describe 'program builder' {
    It 'keeps -BeforeReplace third, so a stop step given by position still runs before a running program is replaced' {
        $names = @((Get-Command Build-JanOSProgram).ScriptBlock.Ast.Body.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
        $names[0..2] -join ',' | Should -Be 'Name,References,BeforeReplace'
    }
}

Describe 'windowless task launcher' {
    It 'runs a script with its arguments, spaces and quotes kept, and returns its exit code' {
        if (-not (Get-CSharpCompiler)) { Set-ItResult -Skipped -Because 'no C# compiler of .NET Framework 4'; return }
        $exe = Join-Path $Temp 'JanOSRun.exe'
        & (Get-CSharpCompiler) /nologo /target:winexe "/out:$exe" (Join-Path $Root 'src\JanOSRun.cs') | Out-Null
        $LASTEXITCODE | Should -Be 0
        $dir = Join-Path $Temp 'run test'
        New-Item -ItemType Directory -Force $dir | Out-Null
        $script = Join-Path $dir 'args.ps1'
        $out = Join-Path $dir 'out.txt'
        Set-Content -LiteralPath $script -Value ('$args -join "|" | Set-Content -LiteralPath "' + $out + '"; exit 7')
        $p = Start-Process $exe -ArgumentList ('"{0}"' -f $script), 'update', 'check', '-Notify', '"two words"' -PassThru -Wait
        $p.ExitCode | Should -Be 7
        (Get-Content -LiteralPath $out) | Should -Be 'update|check|-Notify|two words'
    }
}

Describe 'JanOS Desktop' {
    It 'builds, runs a preview and quits at once when asked' {
        if (-not (Get-CSharpCompiler)) { Set-ItResult -Skipped -Because 'no C# compiler of .NET Framework 4'; return }
        $src = Join-Path $Root 'src\JanOSDesktop.cs'
        # without Windows' media controls (no Now Playing), as on old Windows 10
        $out = & (Get-CSharpCompiler) /nologo /target:winexe /warn:4 /define:NOMEDIA "/out:$(Join-Path $Temp 'JanOSDesktop-nomedia.exe')" $src 2>&1
        $LASTEXITCODE | Should -Be 0
        "$out" | Should -Not -Match 'warning'
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        $refs = @(Get-JanOSDesktopReferenceList | ForEach-Object { "/reference:$_" })
        if ($refs.Count) { $refs += '/nowarn:1701,1702' } else { $refs = @('/define:NOMEDIA') }
        $out = & (Get-CSharpCompiler) /nologo /target:winexe /warn:4 "/out:$exe" @refs $src 2>&1
        $LASTEXITCODE | Should -Be 0
        "$out" | Should -Not -Match 'warning'
        $p = Start-Process $exe -ArgumentList '-preview', '60' -PassThru
        try {
            $quit = $null
            for ($i = 0; $i -lt 40 -and -not $quit -and -not $p.HasExited; $i++) {
                Start-Sleep -Milliseconds 250
                try { $quit = [Threading.EventWaitHandle]::OpenExisting('Local\JanOSDesktopPreviewQuit') } catch { $quit = $null }
            }
            $log = Join-Path $env:LOCALAPPDATA 'JanOS\desktop.log'
            $why = if (Test-Path -LiteralPath $log) { (Get-Content -LiteralPath $log -Tail 8) -join ' / ' } else { 'no desktop.log' }
            $p.HasExited | Should -BeFalse -Because "the preview should keep running ($why)"
            $quit | Should -Not -BeNullOrEmpty -Because "the preview makes its quit event ($why)"
            [void]$quit.Set()
            $p.WaitForExit(5000) | Should -BeTrue
            $p.ExitCode | Should -Be 0
        } finally { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
    }

    It 'copies, duplicates, renames and moves files (Files)' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $work = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetType('FileWork')
        [string]$dir = Join-Path $Temp 'files'
        [string]$from = Join-Path $dir 'from'
        [string]$to = Join-Path $dir 'to'
        New-Item -ItemType Directory -Force $from, $to | Out-Null
        [string]$file = Join-Path $from 'a note.txt'
        Set-Content -LiteralPath $file -Value 'hello'
        $list = [string[]]@($file)
        $wait = { param($Done) for ($i = 0; $i -lt 100 -and -not (& $Done); $i++) { Start-Sleep -Milliseconds 100 }; & $Done }
        $work.GetMethod('CopyTo').Invoke($null, @([IntPtr]::Zero, $list, $to, $null))
        & $wait { Test-Path -LiteralPath (Join-Path $to 'a note.txt') } | Should -BeTrue -Because 'copied'
        Get-Content -LiteralPath (Join-Path $to 'a note.txt') | Should -Be 'hello'
        # into its own folder: a second file with a new name, the first one as it was
        $work.GetMethod('CopyTo').Invoke($null, @([IntPtr]::Zero, $list, $from, $null))
        & $wait { @(Get-ChildItem -LiteralPath $from).Count -eq 2 } | Should -BeTrue -Because 'duplicated'
        $work.GetMethod('NameIt').Invoke($null, @([IntPtr]::Zero, $file, 'b.txt', $null))
        & $wait { (Test-Path -LiteralPath (Join-Path $from 'b.txt')) -and -not (Test-Path -LiteralPath $file) } | Should -BeTrue -Because 'renamed'
        $work.GetMethod('MoveTo').Invoke($null, @([IntPtr]::Zero, [string[]]@(Join-Path $from 'b.txt'), $to, $null))
        & $wait { (Test-Path -LiteralPath (Join-Path $to 'b.txt')) -and -not (Test-Path -LiteralPath (Join-Path $from 'b.txt')) } | Should -BeTrue -Because 'moved'
    }

    It 'counts what is new for the red numbers in JanOS Settings, and forgets a page once it was opened' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
        $board = $asm.GetType('NoticeBoard'); $badges = $asm.GetType('Badges')
        $all = { $d = $badges.GetMethod('All').Invoke($null, $null); ($d.Keys | Sort-Object | ForEach-Object { "$_=$($d[$_])" }) -join ' ' }
        $total = { $badges.GetProperty('Total').GetValue($null, $null) }
        $seen = { param($Page) $board.GetMethod('MarkSeen').Invoke($null, [object[]]@($Page)) }
        # files of its own: never the notices of the person who runs the tests
        $file = Join-Path $Temp 'badge-notices.txt'; $seenFile = Join-Path $Temp 'badge-seen.txt'
        $hidden = [Reflection.BindingFlags]'Public,NonPublic,Static'
        $board.GetField('FilePath', $hidden).SetValue($null, $file)
        $board.GetField('SeenFile', $hidden).SetValue($null, $seenFile)
        $board.GetField('SeenFile', $hidden).GetValue($null) | Should -Be $seenFile
        $ago = (Get-Date).AddMinutes(-5).Ticks
        [IO.File]::WriteAllLines($file, [string[]]@("$ago`tJanOS Protect`ta`tb`tsettings:protect", "$ago`tJanOS Protect`tc`td`tsettings:protect",
                "$ago`tStorage`te`tf`tsettings:storage", "$ago`tWindows Update`tg`th`tsettings:winupdate", "$ago`tClock`tTimer done`t`t"))
        $board.GetMethod('Read', $hidden).Invoke($null, $null)
        & $all | Should -Be 'general=2 protect=2 storage=1 winupdate=1'
        $badges.GetProperty('Windows').SetValue($null, 3, $null)   # three updates wait: the notice about them is not a fourth
        $badges.GetProperty('JanOS').SetValue($null, '9.9.9', $null)
        & $all | Should -Be 'general=5 protect=2 storage=1 update=1 winupdate=3'
        & $total | Should -Be 7
        & $seen 'protect'
        & $all | Should -Be 'general=5 storage=1 update=1 winupdate=3'
        $board.GetProperty('Unread').GetValue($null, $null) | Should -BeTrue
        (Get-Content $seenFile)[1] | Should -BeLike "protect`t*"
        & $seen $null                                              # Notification Center opened: updates still wait
        & $all | Should -Be 'general=4 update=1 winupdate=3'
        $board.GetProperty('Unread').GetValue($null, $null) | Should -BeFalse
        $newer = { param($Noted, $Mine) $badges.GetMethod('NewerJanOS').Invoke($null, [object[]]@($Noted, $Mine)) }
        & $newer '1.4.0' '1.3.4' | Should -Be '1.4.0'
        & $newer '1.3.4' '1.3.4' | Should -BeNullOrEmpty
        & $newer $null '1.3.4' | Should -BeNullOrEmpty
    }

    It 'keeps the menu bar''s icons in order, and knows which fit' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
        $bar = $asm.GetType('BarItems')
        $order = $bar.GetMethod('Order', [type[]]@([string]))
        $all = $bar.GetField('Keys').GetValue($null).Count
        $o = $order.Invoke($null, @('battery, wifi,nonsense,WIFI'))
        $o.Count | Should -Be $all -Because 'nothing is lost or doubled'
        ($o | Select-Object -First 3) -join ',' | Should -Be 'battery,wifi,search'
        $moved = { param($Key, $Left, $Right) ($bar.GetMethod('Moved').Invoke($null, [object[]]@($o, $Key, $Left, $Right)) | Select-Object -First 3) -join ',' }
        & $moved 'search' 'battery' $null | Should -Be 'search,battery,wifi'
        & $moved 'battery' $null 'search' | Should -Be 'wifi,search,battery'
        $fit = { param($Space) $bar.GetMethod('Fit').Invoke($null, [object[]]@([int[]]@(30, 30, 30), $Space, 26)) }
        & $fit 90 | Should -Be 3
        & $fit 89 | Should -Be 2 -Because 'the double arrow needs room too'
        & $fit 60 | Should -Be 1
        & $fit (-50) | Should -Be 0
        $bar.GetMethod('Veil').Invoke($null, @(45, 46)) | Should -Be 46 -Because 'the usual glass looks as before'
        $call = { param($App) $asm.GetType('Senses').GetMethod('IsCall').Invoke($null, @($App)) }
        foreach ($yes in 'ms-teams', 'MSTeams_8wekyb3d8bbwe', 'MicrosoftTeams_8wekyb3d8bbwe', 'Zoom', '5319275A.WhatsAppDesktop_cv1g1gvanyjgm', 'Discord') { & $call $yes | Should -BeTrue -Because $yes }
        foreach ($no in 'chrome', 'obs64', 'ZoomIt', 'Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe') { & $call $no | Should -BeFalse -Because $no }
    }

    It 'knows when Low Power Mode is on' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $low = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetType('LowPower')
        $wanted = { param($Choice, $OnBattery, $Percent, $Active) $low.GetMethod('Wanted').Invoke($null, [object[]]@([string]$Choice, [bool]$OnBattery, [int]$Percent, [bool]$Active)) }
        & $wanted 'battery' $true 90 $false | Should -BeTrue
        & $wanted 'battery' $false 5 $true | Should -BeFalse -Because 'it is plugged in'
        & $wanted 'adapter' $false 90 $false | Should -BeTrue
        & $wanted 'adapter' $true 5 $false | Should -BeFalse
        & $wanted 'always' $false 100 $false | Should -BeTrue
        & $wanted 'never' $true 1 $true | Should -BeFalse
        & $wanted 'low' $true 21 $false | Should -BeFalse
        & $wanted 'low' $true 20 $false | Should -BeTrue
        & $wanted 'low' $true 22 $true | Should -BeTrue -Because 'a reading that wavers does not turn it off'
        & $wanted 'low' $true 24 $true | Should -BeFalse
        & $wanted 'low' $false 10 $true | Should -BeFalse -Because 'it is plugged in'
        $low.GetField('Choices').GetValue($null).Count | Should -Be $low.GetField('Names').GetValue($null).Count
    }

    It 'asks an unused app to quit once, after 20 silent minutes' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $quit = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetType('IdleQuit')
        $minute = { param([string[]]$Unused, [string[]]$Loud) @($quit.GetMethod('Count').Invoke($null, [object[]]@($Unused, $Loud))) -join ',' }
        foreach ($i in 1..19) { & $minute @('a.exe', 'b.exe') @() | Should -Be '' }
        & $minute @('a.exe', 'b.exe') @('B.EXE') | Should -Be 'a.exe' -Because 'b plays sound'
        & $minute @('a.exe', 'b.exe') @() | Should -Be '' -Because 'a was asked already'
        & $minute @('b.exe') @() | Should -Be ''
        foreach ($i in 1..17) { & $minute @('a.exe', 'b.exe') @() | Should -Be '' }
        & $minute @('a.exe', 'b.exe') @() | Should -Be 'b.exe' -Because 'its 20 minutes began after the sound'
        & $minute @('a.exe', 'b.exe') @() | Should -Be ''
        & $minute @('a.exe', 'b.exe') @() | Should -Be 'a.exe' -Because 'a was used in between'
    }

    It 'changes the size of its windows at their edges and corners' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $edges = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetType('Edges')
        $at = { param($X, $Y) $edges.GetMethod('At').Invoke($null, [object[]]@([Drawing.Point]::new($X, $Y), [Drawing.Size]::new(800, 600), 5)) }
        & $at 400 300 | Should -Be 0
        & $at 0 300 | Should -Be 10
        & $at 799 300 | Should -Be 11
        & $at 400 0 | Should -Be 12
        & $at 0 0 | Should -Be 13
        & $at 799 0 | Should -Be 14
        & $at 400 599 | Should -Be 15
        & $at 0 599 | Should -Be 16
        & $at 799 599 | Should -Be 17
        & $at 5 5 | Should -Be 0
    }

    It 'reads how a job of JanOS Protect is getting on' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $type = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetType('ProtectJob')
        $job = [Activator]::CreateInstance($type, @('scan'))
        $read = { param($Line) $type.GetMethod('Read').Invoke($job, [object[]]@(, [string[]]$Line.Split("`t"))) }
        $get = { param($Name) $type.GetField($Name).GetValue($job) }
        & $read "phase`tfiles`tChecking your files"
        & $get 'Percent' | Should -Be -1
        & $read "p`t42`tsetup.exe"
        & $read "n`t946`t0`t1"
        & $read "item`tbad`tx.exe`tSample`t20260101000000-0a1b2c3d"
        & $read "nonsense"
        & $get 'Percent' | Should -Be 42
        & $get 'Checked' | Should -Be 946
        & $get 'Odd' | Should -Be 1
        & $read "done`tbad`tThreats were found`t1 moved"
        & $get 'Title' | Should -Be 'Threats were found'
        $type.GetProperty('Items').GetValue($job, $null).Count | Should -Be 1
    }

    It 'knows which screen is which, also after one is plugged in or out' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        Add-Type -AssemblyName System.Drawing
        $type = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetType('Displays')
        # the main screen, a taller one at its right that begins higher, a small one at its left
        $type.GetMethod('Pretend').Invoke($null, @('0,0,1536,864;1536,-100,1280,1024;-1200,0,1200,800'))
        $all = $type.GetProperty('All').GetValue($null, $null)
        $all.Count | Should -Be 3
        $at = { param($X, $Y) $type.GetMethod('At').Invoke($null, @([Drawing.Point]::new($X, $Y))) }
        (& $at 10 10).X | Should -Be 0
        (& $at 1536 -50).X | Should -Be 1536
        (& $at -300 850).X | Should -Be -1200 -Because 'the nearest one, for a point on none'
        $again = $type.GetMethods() | Where-Object { $_.Name -eq 'Again' -and $_.GetParameters().Count -eq 2 }
        $again.Invoke($null, @($all, [Drawing.Rectangle]::new(1536, 0, 1920, 1080))).X | Should -Be 1536 -Because 'the screen that is there now'
        $again.Invoke($null, @($all, [Drawing.Rectangle]::new(9000, 0, 800, 600))).X | Should -Be 0 -Because 'a screen that is gone: the main one'
        # hot corners only where the pointer stops: not where another screen goes on
        $corner = { param($Screen, $I) $type.GetMethod('Corner').Invoke($null, @($all, $all[$Screen], $I)) }
        & $corner 0 0 | Should -BeFalse -Because 'the left screen goes on there'
        & $corner 0 1 | Should -BeFalse
        & $corner 1 1 | Should -BeTrue
        & $corner 2 0 | Should -BeTrue
        & $corner 2 2 | Should -BeTrue
    }

    It 'keeps a PIN only as a hash, encrypted, and refuses easy ones' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        $bytes = [IO.File]::ReadAllBytes($exe)
        $type = [Reflection.Assembly]::Load($bytes).GetType('LockData')
        [string]$file = Join-Path $Temp 'lock.dat'
        $type.GetField('FilePath').SetValue($null, $file)
        foreach ($bad in '123', '1111', '1234', '9876', '12a4', '1234567890123') { $type.GetMethod('Weak').Invoke($null, @($bad)) | Should -Not -BeNullOrEmpty -Because $bad }
        $type.GetMethod('Weak').Invoke($null, @('2580')) | Should -BeNullOrEmpty
        $type.GetMethod('Check').Invoke($null, @('')) | Should -BeFalse -Because 'no PIN yet: nothing opens'
        $type.GetMethod('SetPin').Invoke($null, @('802514')) | Should -BeTrue
        [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file)) | Should -Not -Match '802514'
        # read again by a program that starts new
        $type = [Reflection.Assembly]::Load($bytes).GetType('LockData')
        $type.GetField('FilePath').SetValue($null, $file)
        $type.GetProperty('HasPin').GetValue($null, $null) | Should -BeTrue
        $type.GetMethod('Check').Invoke($null, @('802514')) | Should -BeTrue
        $type.GetMethod('Check').Invoke($null, @('802515')) | Should -BeFalse
        # a file that was tampered with counts as no PIN: Windows' own lock is used then
        [IO.File]::WriteAllBytes($file, (New-Object byte[] 300))
        $type = [Reflection.Assembly]::Load($bytes).GetType('LockData')
        $type.GetField('FilePath').SetValue($null, $file)
        $type.GetProperty('HasPin').GetValue($null, $null) | Should -BeFalse
        $type.GetMethod('Check').Invoke($null, @('802514')) | Should -BeFalse
    }

    It 'opens for the right face only, and not for a photo of it' {
        $exe = Join-Path $Temp 'JanOSDesktop.exe'
        if (-not (Test-Path -LiteralPath $exe)) { Set-ItResult -Skipped -Because 'JanOS Desktop was not built'; return }
        Add-Type -AssemblyName System.Drawing
        $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
        $judge = $asm.GetType('FaceUnlock+Judge')
        $see = { param($J, $Alike, $Nose, $Times = 1) for ($k = 0; $k -lt $Times; $k++) { $r = $judge.GetMethod('See').Invoke($J, @($true, [single]$Alike, [single]$Nose)) }; $r }
        # without the head turn: two good pictures in a row
        $j = [Activator]::CreateInstance($judge, @($false, [single]0.5, 1, 1))
        & $see $j 0.7 0.5 | Should -Be 1
        & $see $j 0.7 0.5 | Should -Be 3
        # someone else is never let in
        $j = [Activator]::CreateInstance($judge, @($false, [single]0.5, 1, 1))
        & $see $j 0.45 0.5 11 | Should -Be 1
        & $see $j 0.1 0.5 12 | Should -Be 4
        & $see $j 0.9 0.5 | Should -Be 4
        # with it: straight, then to the side asked for; the other side or no turn does not count
        $j = [Activator]::CreateInstance($judge, @($true, [single]0.5, 1, 1))
        & $see $j 0.7 0.5 2 | Should -Be 2
        & $see $j 0.7 0.57 20 | Should -Be 2
        & $see $j 0.7 0.25 5 | Should -Be 2
        & $see $j 0.6 0.7 2 | Should -Be 3
        # someone else for the turn
        $j = [Activator]::CreateInstance($judge, @($true, [single]0.5, 1, 1))
        & $see $j 0.7 0.5 2 | Should -Be 2
        & $see $j 0.1 0.7 5 | Should -Not -Be 3

        # five points of a head, seen by a camera 40 cm away: the nose 2.6 cm out (a head) or flat (a photo of one)
        $turn = {
            param([double]$Degrees, [double]$Out)
            $a = $Degrees * [Math]::PI / 180
            $points = foreach ($p in @(-3.2, -3.4, 0), @(3.2, -3.4, 0), @(0, 0.2, $Out), @(-2.5, 3.8, 0), @(2.5, 3.8, 0)) {
                $x = $p[0] * [Math]::Cos($a) + $p[2] * [Math]::Sin($a)
                $z = 40 - ($p[2] * [Math]::Cos($a) - $p[0] * [Math]::Sin($a))
                New-Object Drawing.PointF ([single](320 + 600 * $x / $z)), ([single](240 + 600 * $p[1] / $z))
            }
            $f = [Activator]::CreateInstance($asm.GetType('FoundFace'))
            $f.GetType().GetField('Points').SetValue($f, [Drawing.PointF[]]$points)
            $f.GetType().GetProperty('Turn').GetValue($f, $null)
        }
        & $turn 0 2.6 | Should -BeGreaterThan 0.49
        & $turn 0 2.6 | Should -BeLessThan 0.51
        [Math]::Abs((& $turn 25 2.6) - 0.5) | Should -BeGreaterThan 0.16
        foreach ($d in -60, -40, -20, 20, 40, 60) { [Math]::Abs((& $turn $d 0) - 0.5) | Should -BeLessThan 0.08 -Because "a photo turned $d degrees" }
    }

    It 'sets Low Power Mode with janos battery' {
        Mock Get-DesktopChoice { 'janos' }
        Set-LowPower 'sometimes' | Should -Be 1
        Set-LowPower 'Low' | Should -Be 0
        Get-JanOSDesktopSetting 'low_power' | Should -Be 'low'
        Mock Get-DesktopChoice { 'mac' }
        Set-LowPower 'always' | Should -Be 1
        Get-JanOSDesktopSetting 'low_power' | Should -Be 'low' -Because 'the Mac desktop has its own way (janos look auto)'
        Remove-Item -LiteralPath $JanOSDesktopSettingsFile
    }

    It 'keeps its settings in desktop.txt' {
        Get-JanOSDesktopSetting 'glass' | Should -BeNullOrEmpty
        Set-JanOSDesktopSetting 'glass' '40'
        Set-JanOSDesktopSetting 'ask' 'https://example.com/?q={q}'
        Get-JanOSDesktopSetting 'glass' | Should -Be '40'
        Get-JanOSDesktopSetting 'ask' | Should -Be 'https://example.com/?q={q}'
        Set-JanOSDesktopSetting 'glass' $null
        (Get-Content -LiteralPath $JanOSDesktopSettingsFile) -match '^glass=' | Should -BeNullOrEmpty
        Get-JanOSDesktopSetting 'ask' | Should -Be 'https://example.com/?q={q}'
        Remove-Item -LiteralPath $JanOSDesktopSettingsFile
    }

    It 'is never started instead of the Mac desktop unless chosen' {
        Get-DesktopChoice | Should -Be 'mac'
        $s = Read-State $UserStateFile
        $s['DesktopChoice'] = 'janos'
        Save-State $s $UserStateFile
        try { Get-DesktopChoice | Should -Be 'janos' }
        finally { $s.Remove('DesktopChoice'); Save-State $s $UserStateFile }
    }
}

Describe 'setup wizard' {
    It 'has every text of English in every language, and English first' {
        $langs = [ordered]@{}; $cur = $null
        foreach ($line in [IO.File]::ReadAllLines((Join-Path $Root 'setup\languages.txt'), [Text.Encoding]::UTF8)) {
            $l = $line.Trim()
            if (-not $l -or $l.StartsWith('#')) { continue }
            if ($l -match '^\[(.+)\]$') { $cur = $Matches[1]; $langs[$cur] = @{}; continue }
            $i = $l.IndexOf('=')
            if ($i -gt 0) { $langs[$cur][$l.Substring(0, $i)] = $l.Substring($i + 1) }
        }
        @($langs.Keys)[0] | Should -Be 'en'
        $langs.Count | Should -BeGreaterThan 15
        $english = @($langs['en'].Keys | Where-Object { 'name', 'font', 'rtl' -notcontains $_ })
        foreach ($code in $langs.Keys) {
            $missing = @($english | Where-Object { -not $langs[$code][$_] })
            "$code missing: $($missing -join ', ')" | Should -Be "$code missing: "
            $langs[$code]['name'] | Should -Not -BeNullOrEmpty
        }
    }
    It 'has every installer message in every language, with the same {0} places' {
        $langs = [ordered]@{}; $cur = $null
        foreach ($line in [IO.File]::ReadAllLines((Join-Path $Root 'src\messages.txt'), [Text.Encoding]::UTF8)) {
            $l = $line.Trim()
            if (-not $l -or $l.StartsWith('#')) { continue }
            if ($l -match '^\[(.+)\]$') { $cur = $Matches[1]; $langs[$cur] = @{}; continue }
            $i = $l.IndexOf('=')
            if ($i -gt 0) { $langs[$cur][$l.Substring(0, $i)] = $l.Substring($i + 1) }
        }
        @($langs.Keys)[0] | Should -Be 'en'
        foreach ($code in $langs.Keys) {
            foreach ($k in $langs['en'].Keys) {
                "$code $k" | Should -Not -Be "$code $k missing" -Because ([string]$langs[$code][$k])
                $langs[$code][$k] | Should -Not -BeNullOrEmpty -Because "$code $k"
                $want = @([regex]::Matches($langs['en'][$k], '\{\d\}') | ForEach-Object { $_.Value } | Sort-Object -Unique) -join ''
                $got = @([regex]::Matches($langs[$code][$k], '\{\d\}') | ForEach-Object { $_.Value } | Sort-Object -Unique) -join ''
                "$code $k $got" | Should -Be "$code $k $want"
            }
        }
        $used = foreach ($f in 'install.ps1', 'uninstall.ps1', 'common.ps1', 'install-admin.ps1', 'uninstall-admin.ps1') {
            [regex]::Matches((Get-Content -LiteralPath (Join-Path $Root "src\$f") -Raw), "Get-Text '(\w+)'") | ForEach-Object { $_.Groups[1].Value }
        }
        foreach ($k in $used) { $langs['en'].Keys | Should -Contain $k }
    }
    It 'texts come in the language asked for, English by default' {
        Set-JanOSLanguage 'de'
        Get-Text 'q_start' | Should -Be 'Starten?'
        Get-Text 'header' '9.9' | Should -BeLike 'JanOS 9.9 *'
        Set-JanOSLanguage 'xx'
        $script:JanOSLanguage | Should -Be 'en'
        Get-Text 'q_start' | Should -Be 'Start?'
    }
    It 'leaves out only parts the installer knows' {
        $cs = Get-Content -LiteralPath (Join-Path $Root 'setup\JanOSSetup.cs') -Raw
        $names = [regex]::Matches([regex]::Match($cs, 'PartNames = \{([^}]+)\}').Groups[1].Value, '"(\w+)"') | ForEach-Object { $_.Groups[1].Value }
        @($names).Count | Should -Be 9
        $t = $null; $e = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $Root 'src\install.ps1'), [ref]$t, [ref]$e)
        $params = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
        foreach ($n in $names) { $params | Should -Contain "Skip$n" }
        $params | Should -Contain 'Include'
    }
}
