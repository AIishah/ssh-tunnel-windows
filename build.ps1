$ErrorActionPreference = 'Stop'
if (-not (Test-Path "$PSScriptRoot\core\sing-box.exe")) { & "$PSScriptRoot\get-singbox.ps1" }
if (-not (Test-Path "$PSScriptRoot\core\geosite-ir.srs") -or -not (Test-Path "$PSScriptRoot\core\geoip-ir.srs")) { & "$PSScriptRoot\get-rules.ps1" }
dotnet publish "$PSScriptRoot\src\SshTunnel.csproj" -c Release -o "$PSScriptRoot\publish"
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
New-Item -ItemType Directory -Force "$PSScriptRoot\publish\core" | Out-Null
Copy-Item "$PSScriptRoot\core\*" "$PSScriptRoot\publish\core" -Force
Write-Host "Done: $PSScriptRoot\publish\SshTunnel.exe"
