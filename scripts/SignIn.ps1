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

function Test-WiredCastSignInTask($Task, [string]$Directory) {
    if (!$Task -or !$Directory) { return $false }
    $user = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (@($Task.Actions).Count -eq 1 -and
        $Task.Actions[0].Execute -eq (Join-Path $Directory 'WiredCast.exe') -and
        $Task.Actions[0].Arguments -eq '--background --fast-sign-in' -and
        $Task.Principal.RunLevel -eq 'Limited' -and $Task.Principal.LogonType -eq 'Interactive' -and
        $Task.Principal.UserId -in @($user.Name, $user.User.Value, $env:USERNAME))
}

function Set-WiredCastSignInTask([string]$Directory, [switch]$Remove, [string]$PreviousDirectory) {
    $name = 'WiredCast sign-in'
    $task = Get-ScheduledTask -TaskPath '\' -TaskName $name -ErrorAction SilentlyContinue
    if (!$Remove -and (Test-WiredCastSignInTask $task $PreviousDirectory)) {
        # Preserve the existing trigger, principal and enabled state on upgrade.
        $updated = New-WiredCastSignInDefinition $Directory
        Set-ScheduledTask -TaskPath '\' -TaskName $name -Action $updated.Actions | Out-Null
        return
    }
    if ($task -and !(Test-WiredCastSignInTask $task $Directory)) {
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
