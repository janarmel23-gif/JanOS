# JanOS - shared helpers. Dot-sourced by the other scripts.
# Works with Windows PowerShell 5.1 (Windows 10 and 11) and PowerShell 7. Plain ASCII on purpose (PS 5.1 + no BOM).
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }

$JanOSVersion = '1.1.0'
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
$WacOSDir = Join-Path $env:LOCALAPPDATA 'Programs\WacOS'
$WacOSSettingsFile = Join-Path $env:APPDATA 'Shell\ajustes.txt'
$ExplorerAdvancedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$UserAgentHeader = @{ 'User-Agent' = 'JanOS-installer' }

# HackBGRT (MIT, github.com/Metabolix/HackBGRT) is downloaded at install time from its official release, pinned + checked.
$HackBGRT = @{
    Version = '2.6.0'
    Url     = 'https://github.com/Metabolix/HackBGRT/releases/download/v2.6.0/HackBGRT-2.6.0.zip'
    Sha256  = '6204911D777AC03E514B90126568EF6FAA1D477779B31C536B142DBA92F4A2C0'
}

# WacOS is separate software with its own license. JanOS never ships it: it only fetches the official release, on the
# user's own PC, when the user agrees. A package is accepted only from the same project and only with a SHA-256 digest.
$WacOSSources = @(
    @{ Name = 'GitHub'; Manifest = 'https://api.github.com/repos/renzyxreal/WacOS/releases/latest'; Origin = 'https://github.com/renzyxreal/WacOS/releases/download/' },
    @{ Name = 'GitLab'; Manifest = 'https://gitlab.com/renzyx/WacOS/-/raw/main/atualizacao.json'; Origin = 'https://gitlab.com/renzyx/WacOS/' }
)
$WacOSReleasePage = 'https://github.com/renzyxreal/WacOS/releases/latest'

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
    $hint = '[y/N]'
    if ($Default) { $hint = '[Y/n]' }
    $a = Read-Host "$Question $hint"
    if ([string]::IsNullOrWhiteSpace($a)) { return $Default }
    return (@('y', 'yes') -contains $a.Trim().ToLower())
}

# Runs one step; a failing step is logged and the next steps still run.
function Invoke-Step {
    param([string]$Title, [scriptblock]$Body)
    Write-Log "[$Title]" 'Cyan'
    try { & $Body } catch { $script:Failures++; Write-Log "  failed: $($_.Exception.Message)" 'Red' }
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
    [pscustomobject]@{ Version = ([string]$rel.tag_name).TrimStart('v'); Url = $url; Name = [string]$asset.name; Sha256 = $Matches[1].ToUpper() }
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
        WacOSSupported = ($build -ge 22621)   # WacOS needs Windows 11 22H2 or newer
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

# ---------------------------------------------------------------- WacOS (installed separately)
function Test-WacOS { Test-Path -LiteralPath (Join-Path $WacOSDir 'bin\WacOSShell.exe') }

function Get-WacOSSetting {
    param([string]$Key)
    if (-not (Test-Path -LiteralPath $WacOSSettingsFile)) { return $null }
    foreach ($l in [IO.File]::ReadAllLines($WacOSSettingsFile)) {
        $p = $l -split '=', 2
        if ($p.Count -eq 2 -and $p[0] -eq $Key) { return $p[1] }
    }
    return $null
}

# $Values: key -> value; a $null value removes the key. Keeps WacOS's format: sorted lines, UTF-8 with BOM.
function Set-WacOSSettings {
    param([hashtable]$Values)
    $lines = @()
    if (Test-Path -LiteralPath $WacOSSettingsFile) { $lines = [IO.File]::ReadAllLines($WacOSSettingsFile) }
    $keep = @($lines | Where-Object { $_ -and -not $Values.ContainsKey(($_ -split '=', 2)[0]) })
    $add = @($Values.Keys | Where-Object { $null -ne $Values[$_] } | ForEach-Object { '{0}={1}' -f $_, $Values[$_] })
    $new = @(@($keep) + @($add) | Sort-Object)
    New-Item -ItemType Directory -Force (Split-Path -Parent $WacOSSettingsFile) | Out-Null
    [IO.File]::WriteAllLines($WacOSSettingsFile, [string[]]$new, (New-Object Text.UTF8Encoding($true)))
}

# ---------------------------------------------------------------- look presets (WacOS settings)
# Tahoe: Liquid Glass and real glass, the newest macOS look. WacOS itself keeps the glass frosted on weak PCs
# ("modo leve"), so Tahoe stays usable there. Fast: plain look, lightest on the PC. Both set the same keys, so
# switching back and forth leaves nothing behind (checked in WacOS's log: "vidro: liquid=1" / "liquid=0").
$Looks = @{
    Tahoe = @{ liquid_glass = '1'; vidro_real = '1' }
    Fast  = @{ liquid_glass = '0'; vidro_real = '0' }
}

function Get-JanOSLook {
    if ((Get-WacOSSetting 'liquid_glass') -eq '1') { return 'Tahoe' }
    return 'Fast'
}

# A PC with 4 logical cores or fewer, or under 8 GB of memory, gets Fast by default.
function Get-DefaultLook {
    $cores = [Environment]::ProcessorCount
    $gb = 8
    try { $gb = [math]::Round((Get-CimInstance Win32_ComputerSystem -ErrorAction Stop).TotalPhysicalMemory / 1GB) } catch { }
    if ($cores -le 4 -or $gb -lt 8) { return 'Fast' }
    return 'Tahoe'
}

# Notes the WacOS values from before JanOS (only the first time for each key), so uninstall can put them back.
function Save-WacOSBefore {
    param([hashtable]$State, [string[]]$Keys)
    $before = @{}
    if ($State.ContainsKey('WacOSSettingsBefore') -and $State['WacOSSettingsBefore']) {
        foreach ($p in $State['WacOSSettingsBefore'].PSObject.Properties) { $before[$p.Name] = $p.Value }
    }
    foreach ($k in $Keys) { if (-not $before.ContainsKey($k)) { $before[$k] = Get-WacOSSetting $k } }
    $State['WacOSSettingsBefore'] = [pscustomobject]$before
}

# WacOS reads its settings when it starts, so it is closed while they change and started again with its own task.
function Stop-WacOS {
    Stop-ScheduledTask -TaskName 'WacOS' -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 16 -and (Get-Process WacOSShell -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
    Get-Process WacOSShell -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 700
}

function Start-WacOS {
    if (Get-ScheduledTask -TaskName 'WacOS' -ErrorAction SilentlyContinue) { Start-ScheduledTask -TaskName 'WacOS' }
    else { Start-Process -FilePath (Join-Path $WacOSDir 'bin\WacOSShell.exe') -WorkingDirectory (Join-Path $WacOSDir 'bin') }
    for ($i = 0; $i -lt 30 -and -not (Get-Process WacOSShell -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
}

function Wait-WacOSSetting {
    param([string]$Key, [string]$Value, [int]$Seconds = 25)
    for ($i = 0; $i -lt ($Seconds * 2); $i++) {
        if ((Get-WacOSSetting $Key) -eq $Value) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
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
