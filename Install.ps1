$ErrorActionPreference='Stop'
if(![Environment]::Is64BitOperatingSystem){throw 'WiredCast requires 64-bit Windows.'}
$admin=([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if(!$admin){
    $p=Start-Process "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -Verb RunAs -ArgumentList ('-NoProfile -ExecutionPolicy RemoteSigned -File "'+$PSCommandPath+'"') -Wait -PassThru
    exit $p.ExitCode
}
$root=Join-Path $env:ProgramW6432 'WiredCast'
$final=Join-Path $root '0.3.0'
New-Item -ItemType Directory -Force $root | Out-Null
if(Get-Process WiredCast -ErrorAction SilentlyContinue){throw 'Close WiredCast before installing the update.'}
$stage=Join-Path $root ('stage-'+[Guid]::NewGuid().ToString('N'))
$backup=$null
$complete=$false
try {
    & "$PSScriptRoot\Build.ps1" -Output $stage -UseReleaseBinaries:(Test-Path -LiteralPath "$PSScriptRoot\WiredCast.sha256")
    if(Test-Path $final){$backup=Join-Path $root ('previous-'+[Guid]::NewGuid().ToString('N')); Move-Item -LiteralPath $final -Destination $backup}
    Move-Item -LiteralPath $stage -Destination $final
    $menu=Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'WiredCast.lnk'
    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($menu)
    $link.TargetPath="$final\WiredCast.exe"; $link.WorkingDirectory=$final;$link.Save()
    $key='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WiredCast'
    New-Item $key -Force | Out-Null
    $meta=@{DisplayName='WiredCast';DisplayVersion='0.3.0';InstallLocation=$final;DisplayIcon="$final\WiredCast.exe";UninstallString=('powershell.exe -NoProfile -File "'+$final+'\Uninstall.ps1"')}
    foreach($name in $meta.Keys){New-ItemProperty $key -Name $name -Value $meta[$name] -PropertyType String -Force | Out-Null}
    foreach($proto in 'TCP','UDP'){
        $rule="WiredCast-AirPlay-$proto"
        $opts=@{Program="$final\AirPlay\uxplay.exe";RemoteAddress='LocalSubnet';Protocol=$proto;Action='Allow';Direction='Inbound';Profile='Any'}
        if(Get-NetFirewallRule -Name $rule -ErrorAction SilentlyContinue){Set-NetFirewallRule -Name $rule @opts | Out-Null}
        else {New-NetFirewallRule -Name $rule -DisplayName "WiredCast AirPlay ($proto)" @opts | Out-Null}
    }
    $complete=$true
} catch {
    if($backup -and (Test-Path -LiteralPath $backup)){
        if(Test-Path -LiteralPath $final){Move-Item -LiteralPath $final -Destination $stage}
        Move-Item -LiteralPath $backup -Destination $final
    }
    throw
} finally {
    $cleanup=@($stage)
    if($complete){$cleanup+=@($backup)}
    foreach($dir in $cleanup){if($dir -and (Test-Path -LiteralPath $dir) -and (Split-Path ([IO.Path]::GetFullPath($dir))) -eq $root){Remove-Item -LiteralPath $dir -Recurse -Force}}
}
Write-Host "Installed $final\WiredCast.exe"
