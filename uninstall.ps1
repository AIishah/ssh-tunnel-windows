param([switch]$RemoveSettings, [string]$SettingsDir)
$ErrorActionPreference = 'Stop'
if (-not $SettingsDir) { $SettingsDir = Join-Path $env:LOCALAPPDATA 'SshTunnel' }
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $extra = if ($RemoveSettings) { '-RemoveSettings' } else { '' }
    Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`" -SettingsDir `"$SettingsDir`" $extra"
    return
}
Unregister-ScheduledTask -TaskName 'SshTunnel' -Confirm:$false -ErrorAction SilentlyContinue
Get-Process SshTunnel -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
$target = Join-Path $env:ProgramFiles 'SshTunnel'
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
Remove-Item "$([Environment]::GetFolderPath('CommonPrograms'))\SshTunnel.lnk" -ErrorAction SilentlyContinue
if ($RemoveSettings -and (Test-Path $SettingsDir)) { Remove-Item $SettingsDir -Recurse -Force }
Write-Host 'Removed.'
