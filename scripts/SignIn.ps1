# The normal Run entry remains the user-facing switch in Windows Startup apps.
# The scheduled action checks that setting again before creating any windows.
function New-WiredCastSignInDefinition([string]$Directory) {
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $action = New-ScheduledTaskAction -Execute (Join-Path $Directory 'WiredCast.exe') -Argument '--background --fast-sign-in' -WorkingDirectory $Directory
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
    New-ScheduledTask -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'Starts WiredCast at sign-in when enabled in Windows Startup apps.'
}

function Set-WiredCastSignInTask([string]$Directory, [switch]$Remove) {
    $name = 'WiredCast sign-in'
    $exe = Join-Path $Directory 'WiredCast.exe'
    $task = Get-ScheduledTask -TaskPath '\' -TaskName $name -ErrorAction SilentlyContinue
    if ($task -and (@($task.Actions).Count -ne 1 -or $task.Actions[0].Execute -ne $exe -or
        $task.Actions[0].Arguments -ne '--background --fast-sign-in')) {
        Write-Warning 'Another task uses the WiredCast sign-in name. It was left unchanged.'
        return
    }
    if ($Remove) {
        if ($task) { Unregister-ScheduledTask -TaskPath '\' -TaskName $name -Confirm:$false }
        return
    }
    if ($task) { return }
    $definition = New-WiredCastSignInDefinition $Directory
    Register-ScheduledTask -TaskPath '\' -TaskName $name -InputObject $definition | Out-Null
}
