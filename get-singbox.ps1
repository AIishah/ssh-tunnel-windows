# Downloads the pinned official sing-box release into .\core and verifies its SHA-256.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '1.14.12'
$sha256  = '9ac21f14aa2b5e7c9f93109959403fcdbce16932af774e134c34f0ee0da89a47'
$name    = "sing-box-$version-windows-amd64"
$zip     = Join-Path $env:TEMP "$name.zip"
$unzip   = Join-Path $env:TEMP "sshtunnel-$([guid]::NewGuid())"

Invoke-WebRequest "https://github.com/SagerNet/sing-box/releases/download/v$version/$name.zip" -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $sha256) { throw 'SHA-256 mismatch; not extracting.' }
Expand-Archive $zip -DestinationPath $unzip
New-Item -ItemType Directory -Force "$PSScriptRoot\core" | Out-Null
Copy-Item "$unzip\$name\*" "$PSScriptRoot\core" -Force
Remove-Item $unzip, $zip -Recurse -Force
Write-Host "sing-box $version is in $PSScriptRoot\core"
