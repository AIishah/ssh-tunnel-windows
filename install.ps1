param([string]$UserSid, [string]$UserName)
$ErrorActionPreference = 'Stop'
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $UserSid) { $UserSid = $me.User.Value; $UserName = $me.Name }
if (-not ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`" -UserSid $UserSid -UserName `"$UserName`""
    return
}
if ($me.User.Value -ne $UserSid) { throw 'Your Windows account must be a member of Administrators.' }

$source = Join-Path $PSScriptRoot 'publish'
if (-not (Test-Path "$source\SshTunnel.exe") -or -not (Test-Path "$source\core\sing-box.exe")) { throw 'Run build.ps1 first.' }
$target = Join-Path $env:ProgramFiles 'SshTunnel'

Get-Process SshTunnel -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$source\*" $target -Recurse -Force

$action = New-ScheduledTaskAction -Execute "$target\SshTunnel.exe" -Argument '--tray' -WorkingDirectory $target
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $UserName
$principal = New-ScheduledTaskPrincipal -UserId $UserName -LogonType Interactive -RunLevel Highest
# Without these the task is not started on battery and is killed after 3 days.
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 4
Register-ScheduledTask -TaskName 'SshTunnel' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null

$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('CommonPrograms'))\SshTunnel.lnk")
$link.TargetPath = "$target\SshTunnel.exe"
$link.Save()

Start-Process "$target\SshTunnel.exe"
Write-Host "Installed to $target"
