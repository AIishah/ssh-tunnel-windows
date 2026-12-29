# Starts the app in the tray at logon, elevated and without a UAC prompt.
param([Parameter(Mandatory)][string]$User)
$ErrorActionPreference = 'Stop'
$action = New-ScheduledTaskAction -Execute "$PSScriptRoot\SshTunnel.exe" -Argument '--tray' -WorkingDirectory $PSScriptRoot
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $User
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 4
Register-ScheduledTask -TaskName 'SshTunnel' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
