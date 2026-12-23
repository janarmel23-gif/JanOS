# Signs JanOS Protect's list, for whoever publishes it. Not part of what JanOS installs.
#   .\tools\protect-sign.ps1 -NewKey     once: makes the signing key and writes rules\protect-key.txt (the public half)
#   .\tools\protect-sign.ps1             after every change of rules\protect-rules.json: writes protect-rules.json.sig
#   .\tools\protect-sign.ps1 -Check      is the signature beside the list right?
# The private half stays in Windows' own key store of your account on this PC. It cannot be exported and is never written
# to a file, so it cannot be pushed by mistake. If it is lost, make a new one and bring out a JanOS release with the new
# rules\protect-key.txt: PCs trust the key that came with their JanOS.
param([switch]$NewKey, [switch]$Check, [string]$KeyName = 'JanOS Protect signing key')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'src\common.ps1')
. (Join-Path $root 'src\features.ps1')
. (Join-Path $root 'src\protect.ps1')
$list = Join-Path $root 'rules\protect-rules.json'
$keyFile = Join-Path $root 'rules\protect-key.txt'
$utf8 = New-Object Text.UTF8Encoding($false)

if ($NewKey) {
    if ([Security.Cryptography.CngKey]::Exists($KeyName)) { throw "there is already a key named '$KeyName' on this PC" }
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, $KeyName)
    $public = [Convert]::ToBase64String($key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
    [IO.File]::WriteAllText($keyFile, "# The public key that JanOS Protect's list is signed with (ECDSA P-256). The private key is not here.`n$public`n", $utf8)
    Write-Host "The key is made. Its public half: $keyFile" -ForegroundColor Green
}
$json = [IO.File]::ReadAllText($list)
$rules = ConvertFrom-ProtectRules $json
if (-not (Test-ProtectRulesWork $rules)) { throw 'the list does not find its own test file' }
if (-not $Check) {
    $signer = New-Object Security.Cryptography.ECDsaCng ([Security.Cryptography.CngKey]::Open($KeyName))
    $signer.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
    [IO.File]::WriteAllText("$list.sig", "janos-protect-signature-v1`n$([Convert]::ToBase64String($signer.SignData((Get-ProtectSignedBytes $json))))`n", $utf8)
}
if (-not (Test-ProtectSignature $json ([IO.File]::ReadAllText("$list.sig")) (Get-ProtectPublicKey))) { Write-Host 'The signature is NOT right.' -ForegroundColor Red; exit 1 }
Write-Host "$($rules.Version) is signed: $($rules.Signatures.Count) known files, $($rules.Yara.Count) rules. Push the list and its .sig together." -ForegroundColor Green
