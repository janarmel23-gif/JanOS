# JanOS - shared helpers. Dot-sourced by the other scripts.
# Works with Windows PowerShell 5.1 (Windows 10 and 11) and PowerShell 7. Plain ASCII on purpose (PS 5.1 + no BOM).
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }

$JanOSVersion = '1.3.1'
# The GitHub repository JanOS updates itself from (owner/name). Change it if you publish JanOS under another name.
$JanOSRepo = 'janarmel23-gif/JanOS'
$script:Failures = 0
$SrcDir = $PSScriptRoot
$PackageDir = Split-Path -Parent $PSScriptRoot
$UserDir = Join-Path $env:LOCALAPPDATA 'JanOS'
$AppDir = Join-Path $UserDir 'app'
$SavedLogo = Join-Path $UserDir 'boot-logo.bmp'
$MachineDir = Join-Path $env:ProgramData 'JanOS'
$UserStateFile = Join-Path $UserDir 'state.json'
$MachineStateFile = Join-Path $MachineDir 'state.json'
$GuardTaskName = 'JanOS Boot Guard'
$StartMenuDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\JanOS'
$ExplorerAdvancedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$UserAgentHeader = @{ 'User-Agent' = 'JanOS-installer' }

# HackBGRT (MIT, github.com/Metabolix/HackBGRT) is downloaded at install time from its official release, pinned + checked.
$HackBGRT = @{
    Version = '2.6.0'
    Url     = 'https://github.com/Metabolix/HackBGRT/releases/download/v2.6.0/HackBGRT-2.6.0.zip'
    Sha256  = '6204911D777AC03E514B90126568EF6FAA1D477779B31C536B142DBA92F4A2C0'
}

# ---------------------------------------------------------------- the Mac desktop (third-party software)
# The Mac desktop (menu bar, Dock, Finder...) is WacOS by renzyxx: separate software with its own license
# (personal, non-commercial use; no redistribution). JanOS never ships or changes it: it only fetches the official
# release on the user's own PC when the user agrees, and runs its own tools. Its file, process and task names are
# its own, so they are kept here, in this one place; everything else in JanOS calls it "the Mac desktop".
$DesktopName = 'WacOS'
$DesktopDir = Join-Path $env:LOCALAPPDATA "Programs\$DesktopName"
$DesktopProcess = "$($DesktopName)Shell"
$DesktopExe = Join-Path $DesktopDir "bin\$DesktopProcess.exe"
$DesktopTask = $DesktopName
$DesktopSettingsFile = Join-Path $env:APPDATA 'Shell\ajustes.txt'

# ---------------------------------------------------------------- JanOS Desktop (JanOS's own menu bar and Dock)
# Written for JanOS (src\JanOSDesktop.cs) and built on this PC, so it comes and updates with JanOS from JanOS's own
# GitHub. janos desktop janos|wacos picks which desktop runs; the choice is DesktopChoice in the state file.
$JanOSDesktopProcess = 'JanOSDesktop'
$JanOSDesktopExe = Join-Path $UserDir "bin\$JanOSDesktopProcess.exe"
$JanOSDesktopTask = 'JanOS Desktop'
$JanOSDesktopSettingsFile = Join-Path $UserDir 'desktop.txt'
function Get-DesktopChoice { if ((Read-State $UserStateFile)['DesktopChoice'] -eq 'janos') { 'janos' } else { 'mac' } }

# JanOS Desktop's own settings (desktop.txt, key=value): it reads the file again as soon as it changes
function Get-JanOSDesktopSetting {
    param([string]$Name)
    if (-not (Test-Path $JanOSDesktopSettingsFile)) { return $null }
    foreach ($line in [IO.File]::ReadAllLines($JanOSDesktopSettingsFile)) {
        if ($line -match '^\s*([^#=][^=]*?)\s*=\s*(.*?)\s*$' -and $Matches[1] -eq $Name) { return $Matches[2] }
    }
    return $null
}

function Set-JanOSDesktopSetting {
    param([string]$Name, [string]$Value)
    $values = [ordered]@{}
    if (Test-Path $JanOSDesktopSettingsFile) {
        foreach ($line in [IO.File]::ReadAllLines($JanOSDesktopSettingsFile)) {
            if ($line -match '^\s*([^#=][^=]*?)\s*=\s*(.*?)\s*$') { $values[$Matches[1]] = $Matches[2] }
        }
    }
    if ([string]::IsNullOrEmpty($Value)) { $values.Remove($Name) } else { $values[$Name] = $Value }
    $lines = @('# JanOS Desktop settings, key=value (README: JanOS Desktop)') + @($values.Keys | Sort-Object | ForEach-Object { "$_=$($values[$_])" })
    New-Item -ItemType Directory -Force (Split-Path $JanOSDesktopSettingsFile) | Out-Null
    [IO.File]::WriteAllLines($JanOSDesktopSettingsFile, [string[]]$lines, (New-Object Text.UTF8Encoding $false))
}
function Test-JanOSDesktopRunning { [bool](Get-Process $JanOSDesktopProcess -ErrorAction SilentlyContinue) }
# A package is accepted only from the same project and only with a SHA-256 digest.
$DesktopSources = @(
    @{ Name = 'GitHub'; Manifest = "https://api.github.com/repos/renzyxreal/$DesktopName/releases/latest"; Origin = "https://github.com/renzyxreal/$DesktopName/releases/download/" },
    @{ Name = 'GitLab'; Manifest = "https://gitlab.com/renzyx/$DesktopName/-/raw/main/atualizacao.json"; Origin = "https://gitlab.com/renzyx/$DesktopName/" }
)
$DesktopReleasePage = "https://github.com/renzyxreal/$DesktopName/releases/latest"
# JanOS keeps the Mac desktop's updates: its own update notice and automatic install are off (two of its own settings),
# and janos update installs a new official release of it, then puts the JanOS settings back on it.
$DesktopUpdateOff = @{ avisar_atualizacao = '0'; atualizacao_automatica = '0' }

# The latest official Mac desktop release (its project only): the release, its tag (build-71) and where it came from.
function Get-MacDesktopRelease {
    foreach ($s in $DesktopSources) {
        try {
            $rel = Invoke-RestMethod -UseBasicParsing -Headers $UserAgentHeader -Uri $s.Manifest -TimeoutSec 20
            if ($rel.assets) { return [pscustomobject]@{ Release = $rel; Tag = [string]$rel.tag_name; Source = $s } }
        } catch { Write-Log "  $($s.Name) not reachable: $($_.Exception.Message)" 'DarkGray' }
    }
    return $null
}

# The installed desktop's build (the first line of bin\versao.txt, as build-71), or $null.
function Get-MacDesktopBuild {
    $f = Join-Path $DesktopDir 'bin\versao.txt'
    if (-not (Test-Path -LiteralPath $f)) { return $null }
    $first = @(Get-Content -LiteralPath $f -Encoding UTF8 -TotalCount 1)[0]
    if ($first) { return $first.Trim() } else { return $null }
}

# True when build-NN $Latest is newer than build-NN $Installed.
function Test-NewerBuild {
    param([string]$Latest, [string]$Installed)
    $a = [regex]::Match([string]$Latest, '\d+'); $b = [regex]::Match([string]$Installed, '\d+')
    if (-not $a.Success) { return $false }
    if (-not $b.Success) { return $true }
    return ([long]$a.Value -gt [long]$b.Value)
}
$DesktopCredit = "The Mac desktop is separate software by renzyxx, free for personal, non-commercial use under its own license."

# Names of earlier JanOS versions in state.json, read under their new names.
$StateRenames = @{ "$($DesktopName)SettingsBefore" = 'DesktopSettingsBefore'; "$($DesktopName)InstalledByJanOS" = 'DesktopInstalledByJanOS' }

# ---------------------------------------------------------------- the language of the installer's messages
# The texts are in src\messages.txt (UTF-8, so this file stays plain ASCII): [code], then key=value lines. English is
# the default and fills in any text a language does not have. {0}, {1}... are filled in by Get-Text.
$script:Texts = $null
$script:JanOSLanguage = 'en'
function Set-JanOSLanguage {
    param([string]$Code)
    $all = @{}; $cur = $null
    $file = Join-Path $SrcDir 'messages.txt'
    if (Test-Path -LiteralPath $file) {
        foreach ($line in [IO.File]::ReadAllLines($file, [Text.Encoding]::UTF8)) {
            $l = $line.Trim()
            if (-not $l -or $l.StartsWith('#')) { continue }
            if ($l -match '^\[(.+)\]$') { $cur = $Matches[1]; $all[$cur] = @{}; continue }
            $i = $l.IndexOf('=')
            if ($cur -and $i -gt 0) { $all[$cur][$l.Substring(0, $i).Trim()] = $l.Substring($i + 1).Trim().Replace('\n', "`n") }
        }
    }
    if (-not $Code -or -not $all.ContainsKey($Code)) { $Code = 'en' }
    $script:JanOSLanguage = $Code
    $t = @{}
    foreach ($c in @('en', $Code)) { if ($all.ContainsKey($c)) { foreach ($k in $all[$c].Keys) { $t[$k] = $all[$c][$k] } } }
    $script:Texts = $t
}

function Get-Text {
    param([string]$Key, [object[]]$Arguments = @())
    if ($null -eq $script:Texts) { Set-JanOSLanguage 'en' }
    $s = [string]$script:Texts[$Key]
    if (-not $s) { $s = $Key }
    if ($Arguments.Count) { $s = $s -f $Arguments }
    return $s
}

# ---------------------------------------------------------------- logging, prompts, state
function Write-Log {
    param([string]$Message, [string]$Color = 'Gray')
    Write-Host $Message -ForegroundColor $Color
    if ($script:LogFile) {
        try { Add-Content -LiteralPath $script:LogFile -Value ('{0} {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8 } catch { }
    }
}

function Confirm-Choice {
    param([string]$Question, [bool]$Default = $true)
    if ($script:AssumeYes) { return $Default }
    $hint = Get-Text 'hint_no'
    if ($Default) { $hint = Get-Text 'hint_yes' }
    $a = Read-Host "$Question $hint"
    if ([string]::IsNullOrWhiteSpace($a)) { return $Default }
    $yes = @('y', 'yes') + @((Get-Text 'yes_words') -split ',' | ForEach-Object { $_.Trim().ToLower() } | Where-Object { $_ })
    return ($yes -contains $a.Trim().ToLower())
}

# Runs one step; a failing step is logged and the next steps still run.
function Invoke-Step {
    param([string]$Title, [scriptblock]$Body)
    Write-Log "[$Title]" 'Cyan'
    try { & $Body } catch { $script:Failures++; Write-Log ('  ' + (Get-Text 'failed' $_.Exception.Message)) 'Red' }
}

# Makes a change, or only says what it would do in a dry run.
function Invoke-Change {
    param([string]$What, [scriptblock]$Action)
    if ($script:DryRunMode) { Write-Log "  [dry run] would $What" 'DarkGray'; return }
    Write-Log "  $What"
    & $Action
}

function Test-Admin {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Read-State {
    param([string]$Path)
    $h = @{}
    if (Test-Path -LiteralPath $Path) {
        $o = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($o) { foreach ($p in $o.PSObject.Properties) { $h[$p.Name] = $p.Value } }
    }
    foreach ($old in $StateRenames.Keys) {
        if ($h.ContainsKey($old)) { if (-not $h.ContainsKey($StateRenames[$old])) { $h[$StateRenames[$old]] = $h[$old] }; $h.Remove($old) }
    }
    if ($h.ContainsKey('Skips')) { $h['Skips'] = @(@($h['Skips']) | ForEach-Object { if ($_ -eq $DesktopName) { 'Desktop' } else { $_ } }) }
    return $h
}

function Save-State {
    param([hashtable]$State, [string]$Path)
    New-Item -ItemType Directory -Force (Split-Path -Parent $Path) | Out-Null
    ([pscustomobject]$State) | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Path -Encoding UTF8
}

# Keeps the value from BEFORE the first JanOS install, so a second install never overwrites what uninstall restores.
function Save-Before {
    param([hashtable]$State, [string]$Key, $Value)
    if (-not $State.ContainsKey($Key)) { $State[$Key] = $Value }
}

function Get-FileSha256 { param([string]$Path) (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpper() }

# The latest JanOS release on GitHub: its version and the .zip package, which must carry a SHA-256 digest.
function Get-JanOSRelease {
    $rel = Invoke-RestMethod -UseBasicParsing -Headers $UserAgentHeader -Uri "https://api.github.com/repos/$JanOSRepo/releases/latest" -TimeoutSec 20
    $asset = @($rel.assets) | Where-Object { $_.name -like 'JanOS-*.zip' } | Select-Object -First 1
    if (-not $asset) { throw "the latest JanOS release ($($rel.tag_name)) has no JanOS-*.zip package" }
    $url = [string]$asset.browser_download_url
    if (-not $url.StartsWith("https://github.com/$JanOSRepo/releases/download/", [StringComparison]::OrdinalIgnoreCase)) { throw "the package is not on $JanOSRepo ($url)" }
    if (-not ([string]$asset.digest -match '^sha256:([0-9a-fA-F]{64})$')) { throw 'the package has no SHA-256 to check' }
    $published = $null
    try { $published = ([datetime]$rel.published_at).ToLocalTime() } catch { $published = $null }
    [pscustomobject]@{ Version = ([string]$rel.tag_name).TrimStart('v'); Url = $url; Name = [string]$asset.name; Sha256 = $Matches[1].ToUpper(); Published = $published; Page = [string]$rel.html_url }
}

# ---------------------------------------------------------------- this PC
function Get-WindowsInfo {
    $cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    $build = [int]$cv.CurrentBuild
    # For testing the Windows 10 path on another PC: only honored in a dry run.
    if ($script:DryRunMode -and $env:JANOS_TEST_BUILD -match '^\d+$') { $build = [int]$env:JANOS_TEST_BUILD }
    $name = 'Windows 10'
    if ($build -ge 22000) { $name = 'Windows 11' }
    [pscustomobject]@{
        Build          = $build
        Name           = $name
        Is64           = [Environment]::Is64BitOperatingSystem
        Uefi           = ($env:firmware_type -eq 'UEFI')
        DesktopSupported = ($build -ge 22621)   # the Mac desktop needs Windows 11 22H2 or newer
    }
}

function Get-ScreenSize {
    $v = Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | Where-Object { $_.CurrentVerticalResolution -gt 0 } | Select-Object -First 1
    if ($v) { return [pscustomobject]@{ Width = [int]$v.CurrentHorizontalResolution; Height = [int]$v.CurrentVerticalResolution } }
    return [pscustomobject]@{ Width = 1920; Height = 1080 }
}

function Test-BitLockerOn {
    try {
        $v = Get-CimInstance -Namespace 'root\cimv2\Security\MicrosoftVolumeEncryption' -ClassName Win32_EncryptableVolume -Filter "DriveLetter='$env:SystemDrive'" -ErrorAction Stop
        return ($v.ProtectionStatus -eq 1)
    } catch { return $false }
}

# The "no spinning dots" boot setting (BCD element 0x16000069 in {globalsettings}): its value as bcdedit shows it,
# or $null when not set. Newer bcdedit lists it as "nobootuxprogress" instead of custom:16000069, so both are read.
# Needs administrator rights.
function Get-BootDotsSetting {
    $out = & bcdedit.exe /enum '{globalsettings}' 2>$null
    foreach ($l in $out) { if ($l -match '^\s*(custom:16000069|nobootuxprogress)\s+(\S+)') { return $Matches[2] } }
    return $null
}

# AuthUX in use =the Windows sign-in screen (LogonUX) is loaded from AuthUX.dll
function Test-AuthUX {
    $k = 'HKLM:\SOFTWARE\Microsoft\WindowsRuntime\ActivatableClassId\Windows.Internal.UI.Logon.Controller.LogonUX'
    return ([string](Get-ItemProperty $k -ErrorAction SilentlyContinue).DllPath -like '*AuthUX*')
}

# ---------------------------------------------------------------- the Mac desktop (installed separately)
function Test-MacDesktop { Test-Path -LiteralPath $DesktopExe }
function Test-MacDesktopRunning { [bool](Get-Process $DesktopProcess -ErrorAction SilentlyContinue) }

function Get-DesktopSetting {
    param([string]$Key)
    if (-not (Test-Path -LiteralPath $DesktopSettingsFile)) { return $null }
    foreach ($l in [IO.File]::ReadAllLines($DesktopSettingsFile)) {
        $p = $l -split '=', 2
        if ($p.Count -eq 2 -and $p[0] -eq $Key) { return $p[1] }
    }
    return $null
}

function Read-DesktopSettings {
    $all = @{}
    if (Test-Path -LiteralPath $DesktopSettingsFile) {
        foreach ($l in [IO.File]::ReadAllLines($DesktopSettingsFile)) {
            $p = $l -split '=', 2
            if ($p.Count -eq 2 -and $p[0]) { $all[$p[0]] = $p[1] }
        }
    }
    return $all
}

# $Values: key -> value; a $null value removes the key. Keeps the desktop's format: sorted lines, UTF-8 with BOM.
function Set-DesktopSettings {
    param([hashtable]$Values)
    $lines = @()
    if (Test-Path -LiteralPath $DesktopSettingsFile) { $lines = [IO.File]::ReadAllLines($DesktopSettingsFile) }
    $keep = @($lines | Where-Object { $_ -and -not $Values.ContainsKey(($_ -split '=', 2)[0]) })
    $add = @($Values.Keys | Where-Object { $null -ne $Values[$_] } | ForEach-Object { '{0}={1}' -f $_, $Values[$_] })
    $new = @(@($keep) + @($add) | Sort-Object)
    New-Item -ItemType Directory -Force (Split-Path -Parent $DesktopSettingsFile) | Out-Null
    [IO.File]::WriteAllLines($DesktopSettingsFile, [string[]]$new, (New-Object Text.UTF8Encoding($true)))
}

# ---------------------------------------------------------------- look presets (desktop settings)
# Tahoe: Liquid Glass and real glass, the newest macOS look. The desktop itself keeps the glass frosted on weak PCs,
# so Tahoe stays usable there. Fast: plain look, lightest on the PC. GoldenGate: macOS 27 - real glass, clear, a
# smaller light-glass Dock, a see-through menu bar and smaller desktop icons. All set the same keys ($null = the desktop's own default), so
# switching back and forth leaves nothing behind.
$Looks = @{
    Tahoe      = @{ liquid_glass = '1'; vidro_real = '1'; liquid_estilo = $null; tamanho = $null; dock_cor = $null; dock_opacidade = $null; barra_translucida = $null; mesa_icone_tamanho = $null }
    Fast       = @{ liquid_glass = '0'; vidro_real = '0'; liquid_estilo = $null; tamanho = $null; dock_cor = $null; dock_opacidade = $null; barra_translucida = $null; mesa_icone_tamanho = $null }
    GoldenGate = @{ liquid_glass = '1'; vidro_real = '1'; liquid_estilo = 'nitido'; tamanho = '40'; dock_cor = 'clara'; dock_opacidade = '0.7'; barra_translucida = '1'; mesa_icone_tamanho = '48' }
}
# Fast also turns off the desktop's costly motion and effects. Measured on a 4-core Intel N150: opening System
# Settings froze the desktop about 1 s and held its opening animation 1.5 s; with these, neither (4 of 4 opens).
# animar_abertura: the zoom when an app opens; reduzir_movimento: less motion; minimizar_efeito escala: scale, not
# genie; menu_vidro/barra_vidro: glass menus and menu bar; sombras_mac: drawn window shadows; fundo_dinamico and
# ilha_fundo_animado: moving wallpaper and island background. The other looks use the desktop's own defaults.
$FastSpeed = @{ animar_abertura = '0'; reduzir_movimento = '1'; minimizar_efeito = 'escala'; menu_vidro = '0'; barra_vidro = '0'; sombras_mac = '0'; fundo_dinamico = '0'; ilha_fundo_animado = '0' }
foreach ($lookName in @($Looks.Keys)) {
    foreach ($k in $FastSpeed.Keys) { $Looks[$lookName][$k] = if ($lookName -eq 'Fast') { $FastSpeed[$k] } else { $null } }
}

# False when no look is set in the desktop's settings (never chosen, or a reinstall of the desktop reset them): the
# desktop then runs its own default look, which is not the light Fast one.
function Test-LookSet { $null -ne (Get-DesktopSetting 'liquid_glass') }

function Get-JanOSLook {
    if ((Get-DesktopSetting 'liquid_glass') -ne '1') { return 'Fast' }
    if ((Get-DesktopSetting 'dock_cor') -eq 'clara' -and (Get-DesktopSetting 'barra_translucida') -eq '1') { return 'GoldenGate' }
    return 'Tahoe'
}

# A PC with 4 logical cores or fewer, or under 8 GB of memory, gets Fast by default.
function Get-DefaultLook {
    $cores = [Environment]::ProcessorCount
    $gb = 8
    try { $gb = [math]::Round((Get-CimInstance Win32_ComputerSystem -ErrorAction Stop).TotalPhysicalMemory / 1GB) } catch { }
    if ($cores -le 4 -or $gb -lt 8) { return 'Fast' }
    return 'Tahoe'
}

# Notes the desktop values from before JanOS (only the first time for each key), so uninstall can put them back.
function Save-DesktopBefore {
    param([hashtable]$State, [string[]]$Keys)
    $before = @{}
    if ($State.ContainsKey('DesktopSettingsBefore') -and $State['DesktopSettingsBefore']) {
        foreach ($p in $State['DesktopSettingsBefore'].PSObject.Properties) { $before[$p.Name] = $p.Value }
    }
    foreach ($k in $Keys) { if (-not $before.ContainsKey($k)) { $before[$k] = Get-DesktopSetting $k } }
    $State['DesktopSettingsBefore'] = [pscustomobject]$before
}

# The desktop reads its settings when it starts, so it is closed while they change and started again with its own task.
function Stop-MacDesktop {
    Stop-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 16 -and (Test-MacDesktopRunning); $i++) { Start-Sleep -Milliseconds 500 }
    Get-Process $DesktopProcess -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 700
}

# Never as administrator: a desktop started with administrator rights (JanOS run from an administrator window) loses
# clicks and keeps menus stuck, and the account itself can not close it any more. Explorer starts it as the account.
function Start-MacDesktop {
    if ((Get-DesktopChoice) -eq 'janos') { return }     # JanOS Desktop is the desktop: the Mac desktop stays closed
    if (Get-ScheduledTask -TaskName $DesktopTask -ErrorAction SilentlyContinue) { Start-ScheduledTask -TaskName $DesktopTask }
    elseif (Test-Admin) { Start-Process -FilePath (Join-Path $env:WINDIR 'explorer.exe') -ArgumentList ('"{0}"' -f $DesktopExe) }
    else { Start-Process -FilePath $DesktopExe -WorkingDirectory (Split-Path -Parent $DesktopExe) }
    for ($i = 0; $i -lt 30 -and -not (Test-MacDesktopRunning); $i++) { Start-Sleep -Milliseconds 500 }
}

function Wait-DesktopSetting {
    param([string]$Key, [string]$Value, [int]$Seconds = 25)
    for ($i = 0; $i -lt ($Seconds * 2); $i++) {
        if ((Get-DesktopSetting $Key) -eq $Value) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

# Runs install-admin.ps1 or uninstall-admin.ps1 with one Windows administrator prompt. Returns its exit code.
# ---------------------------------------------------------------- the Mac desktop's icon tools
# They keep their backups (what their undo puts back) in <desktop>\docs. A reinstall of the desktop can leave that
# folder out, and then a tool sets the icons and fails only when it saves the backup: so JanOS makes the folder first.
# What the tool prints goes to the log.
function Invoke-DesktopIconTool {
    param([string]$Name, [switch]$Undo)
    $tool = Join-Path $DesktopDir "tools\$Name"
    if (-not (Test-Path -LiteralPath $tool)) { throw "the desktop's icon tool was not found ($tool)" }
    New-Item -ItemType Directory -Force (Join-Path $DesktopDir 'docs') | Out-Null
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $tool))
    if ($Undo) { $argList += '-Desfazer' }
    $tmp = Join-Path $env:TEMP ('janos-icons-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    $p = Start-Process powershell -ArgumentList $argList -Wait -PassThru -NoNewWindow -RedirectStandardOutput "$tmp.out" -RedirectStandardError "$tmp.err"
    foreach ($f in "$tmp.out", "$tmp.err") {
        if (-not (Test-Path -LiteralPath $f)) { continue }
        foreach ($l in [IO.File]::ReadAllLines($f, [Console]::OutputEncoding)) {
            if ($l.Trim() -and $script:LogFile) { try { Add-Content -LiteralPath $script:LogFile -Value ('{0}     icon tool: {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $l.Trim()) -Encoding UTF8 } catch { } }
        }
        Remove-Item -LiteralPath $f -ErrorAction SilentlyContinue
    }
    if ($p.ExitCode) { throw "$Name ended with code $($p.ExitCode) (its messages are in $($script:LogFile))" }
}

function Test-MacIconsOn {
    ([string](Get-ItemProperty 'HKCU:\Software\Classes\Folder\DefaultIcon' -ErrorAction SilentlyContinue).'(default)') -like '*\icones-sistema\*'
}

# Mac icons left on with no backup to undo them (an earlier run whose backup could not be saved): take out every
# per-user icon setting that points to the desktop's icon folder, so Windows shows its own icons again and the tool
# can start over and save a real backup. The Recycle Bin gets its Windows icons back. Returns how many were cleared.
function Clear-OrphanMacIcon {
    if (Test-Path -LiteralPath (Join-Path $DesktopDir 'docs\backup-icones-sistema.json')) { return 0 }
    $hk = [Microsoft.Win32.Registry]::CurrentUser
    $paths = New-Object System.Collections.Generic.List[string]
    $explorer = 'Software\Microsoft\Windows\CurrentVersion\Explorer'
    foreach ($parent in 'Software\Classes', 'Software\Classes\Applications\Explorer.exe\Drives', "$explorer\CLSID") {
        $k = $hk.OpenSubKey($parent)
        if (-not $k) { continue }
        foreach ($n in $k.GetSubKeyNames()) { $paths.Add("$parent\$n\DefaultIcon") }
        $k.Close()
    }
    $paths.Add("$explorer\Shell Icons")
    $bin = '{645FF040-5081-101B-9F08-00AA002F954E}'
    $count = 0
    foreach ($path in $paths) {
        $k = $hk.OpenSubKey($path, $true)
        if (-not $k) { continue }
        $cleared = 0
        foreach ($v in $k.GetValueNames()) {
            if ([string]$k.GetValue($v, '', 'DoNotExpandEnvironmentNames') -like '*\bin\icones-sistema\*') { $k.DeleteValue($v); $cleared++ }
        }
        if ($cleared -and $path -like "*$bin*") {
            $windows = '%SystemRoot%\System32\imageres.dll,'
            $k.SetValue('', $windows + '-54', 'ExpandString'); $k.SetValue('full', $windows + '-54', 'ExpandString'); $k.SetValue('empty', $windows + '-55', 'ExpandString')
        }
        $empty = $k.ValueCount -eq 0 -and $k.SubKeyCount -eq 0
        $k.Close()
        if ($cleared -and $empty) { $hk.DeleteSubKey($path, $false) }
        $count += $cleared
    }
    return $count
}

# JanOSSetup.exe runs the installer with no window (JANOS_SETUP_UI=1) and shows its progress from the log:
# this log-only line tells it how many more steps ([...] lines) to expect.
$script:SetupUI = [bool]$env:JANOS_SETUP_UI
function Add-SetupStep([int]$Count) {
    if (-not $script:SetupUI -or -not $script:LogFile -or $Count -le 0) { return }
    try { Add-Content -LiteralPath $script:LogFile -Value ('@@steps +{0}' -f $Count) -Encoding UTF8 } catch { }
}

function Invoke-AdminPart {
    param([string]$Script, [string[]]$Steps, [string]$Bmp = '', [string]$Data = '')
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f (Join-Path $SrcDir $Script)),
        '-Steps', ($Steps -join ','), '-LogFile', ('"{0}"' -f $script:LogFile), '-UserDesktop', ('"{0}"' -f $DesktopDir), '-Language', $script:JanOSLanguage)
    if ($Bmp) { $argList += @('-Bmp', ('"{0}"' -f $Bmp)) }
    if ($Data) { $argList += @('-Data', ('"{0}"' -f $Data)) }
    if ($script:DryRunMode) { $argList += '-DryRun' }
    Add-SetupStep $Steps.Count   # each administrator step shows one [...] line
    if ((Test-Admin) -or $script:DryRunMode) { $p = Start-Process powershell -ArgumentList $argList -Wait -PassThru -NoNewWindow }
    else {
        Write-Log ('  ' + (Get-Text 'admin_wait')) 'Yellow'
        $window = @{}
        if ($script:SetupUI) { $window.WindowStyle = 'Hidden' }   # only the Windows prompt shows; the wizard shows the steps
        $p = Start-Process powershell -ArgumentList $argList -Verb RunAs -Wait -PassThru @window
    }
    return $p.ExitCode
}

# ---------------------------------------------------------------- Windows taskbar auto-hide (live, no Explorer restart)
function Initialize-AppBar {
    if ('JanOSAppBar' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class JanOSAppBar {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
  [StructLayout(LayoutKind.Sequential)] public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
  [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string n);
  public static uint GetState() { var d = new APPBARDATA(); d.cbSize = Marshal.SizeOf(d); return (uint)SHAppBarMessage(4, ref d); }
  public static void SetState(uint s) { var d = new APPBARDATA(); d.cbSize = Marshal.SizeOf(d); d.hWnd = FindWindow("Shell_TrayWnd", null); d.lParam = (IntPtr)s; SHAppBarMessage(10, ref d); }
}
'@
}

function Get-TaskbarAutoHide { Initialize-AppBar; return (([JanOSAppBar]::GetState() -band 1) -eq 1) }

function Set-TaskbarAutoHide {
    param([bool]$On)
    Initialize-AppBar
    $s = [JanOSAppBar]::GetState() -band 2      # keep "always on top" (Windows 10)
    if ($On) { $s = $s -bor 1 }
    [JanOSAppBar]::SetState([uint32]$s)
}
