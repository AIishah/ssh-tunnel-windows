# Downloads the Iran rule sets for split tunneling (Chocolate4U/Iran-sing-box-rules) into .\core.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$base = 'https://raw.githubusercontent.com/Chocolate4U/Iran-sing-box-rules/rule-set'
New-Item -ItemType Directory -Force "$PSScriptRoot\core" | Out-Null
foreach ($file in 'geoip-ir.srs', 'geosite-ir.srs') {
    Invoke-WebRequest "$base/$file" -OutFile "$PSScriptRoot\core\$file"
}
