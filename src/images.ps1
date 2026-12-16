# JanOS - images made on the user's PC: the boot logo (24-bit BMP for HackBGRT) and the Windows .ico files
# that the Mac desktop's own icon tools point Windows to. Uses System.Drawing, built into Windows 10 and 11.
Add-Type -AssemblyName System.Drawing

# The JanOS boot logo: a white rounded square with a "J", on black. Original artwork drawn by this code.
function New-JanOSBootLogo {
    param([string]$Path, [int]$ScreenHeight = 1080)
    $canvas = [int][math]::Max(120, [math]::Round($ScreenHeight * 0.19))
    $bmp = New-Object Drawing.Bitmap $canvas, $canvas, ([Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAlias
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([Drawing.Color]::Black)
        $s = [single]($canvas * 0.56); $o = [single](($canvas - $s) / 2); $d = [single]($s * 0.5)
        $shape = New-Object Drawing.Drawing2D.GraphicsPath
        $shape.AddArc($o, $o, $d, $d, 180, 90)
        $shape.AddArc($o + $s - $d, $o, $d, $d, 270, 90)
        $shape.AddArc($o + $s - $d, $o + $s - $d, $d, $d, 0, 90)
        $shape.AddArc($o, $o + $s - $d, $d, $d, 90, 90)
        $shape.CloseFigure()
        $g.FillPath([Drawing.Brushes]::White, $shape)
        $family = 'Segoe UI Semibold'
        if (-not ([Drawing.FontFamily]::Families | Where-Object { $_.Name -eq $family })) { $family = 'Segoe UI' }
        $font = New-Object Drawing.Font $family, ([single]($s * 0.72)), ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
        $fmt = New-Object Drawing.StringFormat
        $fmt.Alignment = [Drawing.StringAlignment]::Center
        $fmt.LineAlignment = [Drawing.StringAlignment]::Center
        $g.DrawString('J', $font, [Drawing.Brushes]::Black, (New-Object Drawing.RectangleF $o, ($o + $s * 0.02), $s, $s), $fmt)
        $font.Dispose(); $shape.Dispose()
    } finally { $g.Dispose() }
    $bmp.Save($Path, [Drawing.Imaging.ImageFormat]::Bmp)
    $bmp.Dispose()
}

# Any picture the user owns (PNG, JPG, BMP, GIF) -> 24-bit BMP on black, scaled to fit the screen.
function Convert-ToBootBmp {
    param([string]$Source, [string]$Path, [int]$ScreenWidth = 1920, [int]$ScreenHeight = 1080, [int]$TargetHeight = 0)
    $full = (Resolve-Path -LiteralPath $Source).Path
    $img = [Drawing.Image]::FromFile($full)
    try {
        $fit = [math]::Min(($ScreenWidth * 0.6) / $img.Width, ($ScreenHeight * 0.5) / $img.Height)
        if ($TargetHeight -gt 0) { $scale = [math]::Min($fit, $TargetHeight / $img.Height) }   # -TargetHeight: grow or shrink to it
        else { $scale = [math]::Min(1.0, $fit) }                                                # otherwise only shrink a picture too big
        if ($scale -eq 1.0 -and (Test-BootBmp $full)) { $img.Dispose(); $img = $null; Copy-Item -LiteralPath $full -Destination $Path -Force; return }
        $w = [int][math]::Max(1, [math]::Round($img.Width * $scale))
        $h = [int][math]::Max(1, [math]::Round($img.Height * $scale))
        $bmp = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([Drawing.Color]::Black)
        $g.DrawImage($img, 0, 0, $w, $h)
        $g.Dispose()
        $bmp.Save($Path, [Drawing.Imaging.ImageFormat]::Bmp)
        $bmp.Dispose()
    } finally { if ($img) { $img.Dispose() } }
}

# The boot picture for this screen. Kind 'builtin': the JanOS logo, drawn big and scaled to about a fifth of the
# screen height, like the Apple logo on a Mac. Kind 'own': the user's picture, only shrunk when it is too big.
function New-BootBmp {
    param([string]$Source, [string]$Kind, [string]$Path, [int]$ScreenWidth = 1920, [int]$ScreenHeight = 1080)
    if ($Kind -eq 'builtin' -and $Source -and (Test-Path -LiteralPath $Source)) {
        Convert-ToBootBmp -Source $Source -Path $Path -ScreenWidth $ScreenWidth -ScreenHeight $ScreenHeight -TargetHeight ([int]($ScreenHeight * 0.19))
    } elseif ($Kind -eq 'builtin') { New-JanOSBootLogo -Path $Path -ScreenHeight $ScreenHeight }
    else { Convert-ToBootBmp -Source $Source -Path $Path -ScreenWidth $ScreenWidth -ScreenHeight $ScreenHeight }
    if (-not (Test-BootBmp $Path)) { throw 'the picture could not be made as a 24-bit BMP' }
}

# HackBGRT wants a 24-bit BMP with a 54-byte header.
function Test-BootBmp {
    param([string]$Path)
    $b = [IO.File]::ReadAllBytes($Path)
    return ($b.Length -gt 54 -and $b[0] -eq 0x42 -and $b[1] -eq 0x4D -and [BitConverter]::ToUInt32($b, 10) -eq 54 -and
        [BitConverter]::ToUInt32($b, 14) -eq 40 -and [BitConverter]::ToUInt16($b, 28) -eq 24 -and [BitConverter]::ToUInt32($b, 30) -eq 0)
}

# One picture -> .ico with PNG frames from 16 to 256 px (read by Windows Vista and newer).
function Save-Ico {
    param([string]$Source, [string]$Path)
    $sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
    $frames = New-Object System.Collections.Generic.List[object]
    $src = [Drawing.Image]::FromFile($Source)
    try {
        $side = [math]::Max($src.Width, $src.Height)
        foreach ($sz in $sizes) {
            $bmp = New-Object Drawing.Bitmap $sz, $sz, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $g = [Drawing.Graphics]::FromImage($bmp)
            $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $g.Clear([Drawing.Color]::Transparent)
            $w = $src.Width * $sz / $side; $h = $src.Height * $sz / $side
            $g.DrawImage($src, [single](($sz - $w) / 2), [single](($sz - $h) / 2), [single]$w, [single]$h)
            $g.Dispose()
            $ms = New-Object IO.MemoryStream
            $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
            $bmp.Dispose()
            $frames.Add(@($sz, $ms.ToArray()))
        }
    } finally { $src.Dispose() }
    $fs = [IO.File]::Create($Path)
    $bw = New-Object IO.BinaryWriter $fs
    try {
        $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        foreach ($f in $frames) {
            $edge = [byte]0
            if ($f[0] -lt 256) { $edge = [byte]$f[0] }
            $bw.Write($edge); $bw.Write($edge); $bw.Write([byte]0); $bw.Write([byte]0)
            $bw.Write([uint16]1); $bw.Write([uint16]32)
            $bw.Write([uint32]$f[1].Length); $bw.Write([uint32]$offset)
            $offset += $f[1].Length
        }
        foreach ($f in $frames) { $bw.Write([byte[]]$f[1]) }
    } finally { $bw.Close() }
}

# The .ico names the desktop's tools\icones-sistema.ps1 and icones-sistema-extra.ps1 point Windows to, built from the Mac
# icon pictures that the Mac desktop itself installed on this PC (icones\tahoe, icones\leopard). Every name must exist,
# otherwise Windows would show a blank icon. Returns the names that had no picture.
function New-SystemIconSet {
    param([string]$IconRoot, [string]$OutDir)
    $T = Join-Path $IconRoot 'tahoe'; $L = Join-Path $IconRoot 'leopard'; $S = Join-Path $IconRoot 'sequoia'
    function First { foreach ($p in $args) { if (Test-Path -LiteralPath $p) { return $p } }; return $null }
    $map = [ordered]@{
        'pasta'           = First "$T\folder default.png" "$L\folder default.png"
        'pasta-home'      = First "$T\folder home.png" "$L\folder home.png"
        'pasta-desktop'   = First "$T\folder desktop.png" "$L\folder desktop.png"
        'pasta-docs'      = First "$T\folder docs.png" "$L\folder documents.png"
        'pasta-downloads' = First "$T\folder downloads.png" "$L\folder downloads.png"
        'pasta-music'     = First "$T\folder music.png" "$L\folder music.png"
        'pasta-pictures'  = First "$T\folder pictures.png" "$L\folder pictures.png"
        'pasta-videos'    = First "$T\folder videos.png" "$L\folder movies.png"
        'lixeira-cheia'   = First "$T\trashfull@2x.png" "$L\trashfull@2x.png"
        'lixeira-vazia'   = First "$T\trashempty@2x.png" "$L\trashempty@2x.png"
        'computador'      = First "$L\HD.png" "$S\HD.png"
        'disco'           = First "$L\HD.png" "$S\HD.png"
        'cd'              = First "$L\CD.png"
    }
    $generic = First "$L\doc generico.png"
    $docs = @(
        @{ Pic = "$L\doc generico.png"; Names = 'generico' },
        @{ Pic = "$L\doc texto.png"; Names = 'texto', 'txt', 'ini', 'md' },
        @{ Pic = "$L\doc log.png"; Names = 'log' },
        @{ Pic = "$L\doc rich.png"; Names = 'rtf' },
        @{ Pic = "$L\doc pdf.png"; Names = 'pdf' },
        @{ Pic = "$T\Preview.png"; Names = 'imagem', 'png', 'jpg', 'gif', 'bmp', 'webp', 'heic', 'svg' },
        @{ Pic = "$L\doc audio.png"; Names = 'audio', 'midia', 'mp3', 'wav', 'flac', 'm4a', 'ogg', 'aif' },
        @{ Pic = "$T\QuickTime Player.png"; Names = 'video', 'mp4', 'mkv', 'mov', 'avi', 'webm' },
        @{ Pic = "$L\doc html.png"; Names = 'web', 'html' },
        @{ Pic = "$L\doc xml.png"; Names = 'xml' },
        @{ Pic = "$L\doc script.png"; Names = 'codigo', 'json', 'js', 'css', 'ps1', 'bat', 'cmd' },
        @{ Pic = "$L\doc python.png"; Names = 'py' },
        @{ Pic = "$L\doc cpp.png"; Names = 'cpp' },
        @{ Pic = "$L\doc c.png"; Names = 'h' },
        @{ Pic = "$L\doc word.png"; Names = 'docx' },
        @{ Pic = "$L\doc planilha.png"; Names = 'xlsx', 'csv' },
        @{ Pic = "$L\doc apresentacao.png"; Names = 'pptx' },
        @{ Pic = "$L\doc zip.png"; Names = 'zip' }
    )
    foreach ($d in $docs) {
        $pic = First $d.Pic $generic
        foreach ($n in $d.Names) { $map["doc-$n"] = $pic }
    }
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $missing = @()
    foreach ($name in $map.Keys) {
        if (-not $map[$name]) { $missing += $name; continue }
        Save-Ico -Source $map[$name] -Path (Join-Path $OutDir "$name.ico")
    }
    return [pscustomobject]@{ Made = $map.Count - $missing.Count; Missing = $missing }
}
