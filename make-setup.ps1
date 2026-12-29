# Builds dist\SshTunnel-Setup.exe. The target PC needs neither .NET nor the project files.
$ErrorActionPreference = 'Stop'
if (-not (Test-Path "$PSScriptRoot\core\sing-box.exe")) { & "$PSScriptRoot\get-singbox.ps1" }
if (-not (Test-Path "$PSScriptRoot\core\geosite-ir.srs") -or -not (Test-Path "$PSScriptRoot\core\geoip-ir.srs")) { & "$PSScriptRoot\get-rules.ps1" }

$iscc = Get-ChildItem "${env:ProgramFiles(x86)}\Inno Setup *\ISCC.exe", "$env:ProgramFiles\Inno Setup *\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup *\ISCC.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1
if (-not $iscc) { throw 'Inno Setup not found. Run: winget install JRSoftware.InnoSetup' }

$app = "$PSScriptRoot\dist\app"
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
dotnet publish "$PSScriptRoot\src\SshTunnel.csproj" -c Release --self-contained true -p:IncludeNativeLibrariesForSelfExtract=true -o $app
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
New-Item -ItemType Directory -Force "$app\core" | Out-Null
Copy-Item "$PSScriptRoot\core\*" "$app\core" -Force

& $iscc.FullName "$PSScriptRoot\setup.iss"
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed.' }
Write-Host "Done: $PSScriptRoot\dist\SshTunnel-Setup.exe"
