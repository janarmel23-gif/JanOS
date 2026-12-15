# JanOS one-line install. In PowerShell:
#   irm https://raw.githubusercontent.com/janarmel23-gif/JanOS/main/get.ps1 | iex
# Downloads the latest JanOS release from GitHub, checks its SHA-256, and starts the installer (it asks before changing
# anything). Works in Windows PowerShell 5.1 (Windows 10 and 11) and PowerShell 7.
& {
    $repo = 'janarmel23-gif/JanOS'
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $headers = @{ 'User-Agent' = 'JanOS-installer' }
    Write-Host 'JanOS: looking for the latest release...'
    $rel = Invoke-RestMethod -UseBasicParsing -Headers $headers -Uri "https://api.github.com/repos/$repo/releases/latest"
    $asset = @($rel.assets) | Where-Object { $_.name -like 'JanOS-*.zip' } | Select-Object -First 1
    if (-not $asset) { throw "The latest JanOS release has no JanOS-*.zip package: https://github.com/$repo/releases" }
    $url = [string]$asset.browser_download_url
    if (-not $url.StartsWith("https://github.com/$repo/releases/download/", [StringComparison]::OrdinalIgnoreCase)) { throw "Unexpected download address: $url" }
    if (-not ([string]$asset.digest -match '^sha256:([0-9a-fA-F]{64})$')) { throw 'The package has no SHA-256 to check. Nothing was installed.' }
    $sha = $Matches[1].ToUpper()
    $tmp = Join-Path $env:TEMP ('janos-get-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    $zip = Join-Path $tmp $asset.name
    Write-Host "Downloading $($asset.name)..."
    Invoke-WebRequest -UseBasicParsing -Headers $headers -Uri $url -OutFile $zip
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToUpper() -ne $sha) { throw 'The download does not match the published SHA-256. Nothing was installed.' }
    Write-Host 'SHA-256 checked.'
    Expand-Archive -LiteralPath $zip -DestinationPath (Join-Path $tmp 'pkg') -Force
    $setup = Get-ChildItem -LiteralPath (Join-Path $tmp 'pkg') -Recurse -Filter install.ps1 | Where-Object { $_.Directory.Name -eq 'src' } | Select-Object -First 1
    if (-not $setup) { throw 'The package has no src\install.ps1.' }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $setup.FullName
}
