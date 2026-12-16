# Builds JanOSSetup.exe, the JanOS setup wizard, from setup\JanOSSetup.cs with the C# compiler of .NET Framework 4
# that comes with Windows. The texts (setup\languages.txt) and the JanOS logo are built into the exe, and its icon is
# made from assets\boot-logo.png. The release workflow runs it and publishes the exe; run it yourself to try a change:
#   powershell -ExecutionPolicy Bypass -File setup\build.ps1 [-Out C:\path\JanOSSetup.exe]
param([string]$Out = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root 'JanOSSetup.exe' }
. (Join-Path $root 'src\images.ps1')

$csc = $null
foreach ($fw in 'Framework64', 'Framework') {
    $c = Join-Path $env:WINDIR "Microsoft.NET\$fw\v4.0.30319\csc.exe"
    if (Test-Path -LiteralPath $c) { $csc = $c; break }
}
if (-not $csc) { throw 'The C# compiler of .NET Framework 4 (csc.exe) was not found.' }
$fwDir = Split-Path -Parent $csc
$version = [regex]::Match((Get-Content -LiteralPath (Join-Path $root 'src\common.ps1') -Raw), "\`$JanOSVersion = '([0-9.]+)'").Groups[1].Value
if (-not $version) { throw 'No $JanOSVersion in src\common.ps1.' }

$work = Join-Path ([IO.Path]::GetTempPath()) ('janos-setup-build-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # the icon: the white rounded square of the JanOS logo, on a clear background
    $logoPng = Join-Path $root 'assets\boot-logo.png'
    $src = New-Object Drawing.Bitmap $logoPng
    try {
        $midY = [int]($src.Height / 2); $midX = [int]($src.Width / 2)
        $left = 0; while ($left -lt $src.Width -and $src.GetPixel($left, $midY).R -lt 128) { $left++ }
        $right = $src.Width - 1; while ($right -gt 0 -and $src.GetPixel($right, $midY).R -lt 128) { $right-- }
        $top = 0; while ($top -lt $src.Height -and $src.GetPixel($midX, $top).R -lt 128) { $top++ }
        $side = [math]::Max($right - $left, 1)
        $corner = $left; while ($corner -lt $right -and $src.GetPixel($corner, $top + 1).R -lt 128) { $corner++ }
        $radius = [math]::Max(4, $corner - $left)
        $icon = New-Object Drawing.Bitmap 256, 256, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [Drawing.Graphics]::FromImage($icon)
        try {
            $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $g.Clear([Drawing.Color]::Transparent)
            $scale = 240.0 / $side
            $offset = 8.0
            $brush = New-Object Drawing.TextureBrush $src
            $brush.TranslateTransform([single]($offset - $left * $scale), [single]($offset - $top * $scale))
            $brush.ScaleTransform([single]$scale, [single]$scale)
            $d = [single](2 * $radius * $scale); $o = [single]$offset; $s = [single]240
            $shape = New-Object Drawing.Drawing2D.GraphicsPath
            $shape.AddArc($o, $o, $d, $d, 180, 90)
            $shape.AddArc($o + $s - $d, $o, $d, $d, 270, 90)
            $shape.AddArc($o + $s - $d, $o + $s - $d, $d, $d, 0, 90)
            $shape.AddArc($o, $o + $s - $d, $d, $d, 90, 90)
            $shape.CloseFigure()
            $g.FillPath($brush, $shape)
            $shape.Dispose(); $brush.Dispose()
        } finally { $g.Dispose() }
        $iconPng = Join-Path $work 'icon.png'
        $icon.Save($iconPng, [Drawing.Imaging.ImageFormat]::Png)
        $icon.Dispose()
    } finally { $src.Dispose() }
    $ico = Join-Path $work 'JanOSSetup.ico'
    Save-Ico -Source $iconPng -Path $ico

    # file details (Properties > Details): name and version
    $info = Join-Path $work 'AssemblyInfo.cs'
    Set-Content -LiteralPath $info -Encoding ASCII -Value @(
        'using System.Reflection;'
        '[assembly: AssemblyTitle("JanOS Setup")]'
        '[assembly: AssemblyProduct("JanOS")]'
        '[assembly: AssemblyDescription("Setup for JanOS, a Mac-style startup and desktop for Windows 10 and 11")]'
        '[assembly: AssemblyCopyright("MIT License")]'
        "[assembly: AssemblyVersion(`"$version.0`")]"
        "[assembly: AssemblyFileVersion(`"$version.0`")]"
        "[assembly: AssemblyInformationalVersion(`"$version`")]"
    )

    $tmpExe = Join-Path $work 'JanOSSetup.exe'
    $refs = 'System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll' |
        ForEach-Object { '/reference:' + (Join-Path $fwDir $_) }
    $cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/codepage:65001', "/out:$tmpExe", "/win32icon:$ico",
        ('/resource:' + (Join-Path $PSScriptRoot 'languages.txt') + ',JanOSSetup.languages.txt'),
        ('/resource:' + $logoPng + ',JanOSSetup.logo.png')) + $refs + @((Join-Path $PSScriptRoot 'JanOSSetup.cs'), $info)
    $output = & $csc @cscArgs 2>&1
    if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $tmpExe)) { throw ("JanOSSetup.exe did not build:`n" + ($output -join "`n")) }

    # every language must have every text
    $p = Start-Process -FilePath $tmpExe -ArgumentList '/check-languages' -Wait -PassThru
    if ($p.ExitCode) { throw 'setup\languages.txt: a language misses a text (compare it with [en]).' }

    Copy-Item -LiteralPath $tmpExe -Destination $Out -Force
    Write-Host ("JanOSSetup.exe {0} built: {1} (SHA-256 {2})" -f $version, $Out, (Get-FileHash -LiteralPath $Out -Algorithm SHA256).Hash)
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
