# Construct only the scheduled task definition. Never call registration or removal in this test.
$ErrorActionPreference='Stop'
. "$PSScriptRoot\..\scripts\SignIn.ps1"
$dir=Join-Path $env:ProgramFiles 'WiredCast\1.0.0'
$current=New-WiredCastSignInDefinition $dir
if ($current.Actions[0].Execute -ne "$dir\WiredCast.exe" -or
    $current.Actions[0].Arguments -ne '--background --fast-sign-in' -or
    $current.Principal.RunLevel -ne 'Limited' -or $current.Principal.LogonType -ne 'Interactive' -or
    $current.Triggers[0].CimClass.CimClassName -ne 'MSFT_TaskLogonTrigger' -or
    $current.Settings.DisallowStartIfOnBatteries -or $current.Settings.StopIfGoingOnBatteries -or
    $current.Settings.ExecutionTimeLimit -ne 'PT0S') { throw 'Invalid sign-in definition' }
'PASS limited interactive logon task definition'
