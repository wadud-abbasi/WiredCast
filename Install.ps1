$ErrorActionPreference='Stop'
if(![Environment]::Is64BitOperatingSystem){throw 'WiredCast requires 64-bit Windows.'}
$admin=([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if(!$admin){
    $p=Start-Process "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -Verb RunAs -ArgumentList ('-NoProfile -ExecutionPolicy RemoteSigned -File "'+$PSCommandPath+'"') -Wait -PassThru
    exit $p.ExitCode
}
$root=Join-Path $env:ProgramW6432 'WiredCast'
$final=Join-Path $root '0.4.0'
New-Item -ItemType Directory -Force $root | Out-Null
if(Get-Process WiredCast,iPadKVM -ErrorAction SilentlyContinue){throw 'Close WiredCast and exit iPadKVM from the notification area before installing.'}
$stage=Join-Path $root ('stage-'+[Guid]::NewGuid().ToString('N'))
$backup=$null
$complete=$false
$createdRules=@()
$redirectedRules=@{}
$published=$false
$menu=Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'WiredCast.lnk'
$key='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WiredCast'
$menuBefore=if(Test-Path -LiteralPath $menu){,([IO.File]::ReadAllBytes($menu))}
$keyExisted=Test-Path -LiteralPath $key
$metadataTouched=$false
. "$PSScriptRoot\scripts\UsbState.ps1"
$meta=@{DisplayName='WiredCast';DisplayVersion='0.4.0';InstallLocation=$final;DisplayIcon="$final\WiredCast.exe";UninstallString=('powershell.exe -NoProfile -File "'+$final+'\Uninstall.ps1"')}
$bindings=@(foreach($name in $meta.Keys){,@($key,$name)})
if($keyExisted){$metaBefore=Get-Snapshot $bindings}
try {
    & "$PSScriptRoot\Build.ps1" -Output $stage -UseReleaseBinaries:(Test-Path -LiteralPath "$PSScriptRoot\WiredCast.sha256")
    if(Test-Path $final){$backup=Join-Path $root ('previous-'+[Guid]::NewGuid().ToString('N')); Move-Item -LiteralPath $final -Destination $backup}
    Move-Item -LiteralPath $stage -Destination $final
    $published=$true
    $metadataTouched=$true
    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($menu)
    $link.TargetPath="$final\WiredCast.exe"; $link.WorkingDirectory=$final;$link.Save()
    if(!$keyExisted){New-Item $key | Out-Null}
    foreach($name in $meta.Keys){New-ItemProperty $key -Name $name -Value $meta[$name] -PropertyType String -Force | Out-Null}
    foreach($proto in 'TCP','UDP'){
        $rule="WiredCast-AirPlay-$proto"
        $opts=@{Program="$final\AirPlay\uxplay.exe";RemoteAddress='LocalSubnet';Protocol=$proto;Action='Allow';Direction='Inbound';Profile='Any'}
        $existing=Get-NetFirewallRule -Name $rule -ErrorAction SilentlyContinue
        if($existing){
            $program=($existing | Get-NetFirewallApplicationFilter).Program
            $previous=Join-Path $root '0.3.0\AirPlay\uxplay.exe'
            if($program -eq $previous){
                $redirectedRules[$rule]=$previous
                $existing | Get-NetFirewallApplicationFilter | Set-NetFirewallApplicationFilter -Program $opts.Program
            }elseif($program -ne $opts.Program){throw "Firewall rule $rule already belongs to another application."}
        }else{
            New-NetFirewallRule -Name $rule -DisplayName "WiredCast AirPlay ($proto)" @opts | Out-Null
            $createdRules+=$rule
        }
    }
    $complete=$true
} catch {
    foreach($rule in $redirectedRules.Keys){
        Get-NetFirewallRule -Name $rule | Get-NetFirewallApplicationFilter | Set-NetFirewallApplicationFilter -Program $redirectedRules[$rule]
    }
    foreach($rule in $createdRules){Remove-NetFirewallRule -Name $rule}
    if($metadataTouched){
        if($null -ne $menuBefore){[IO.File]::WriteAllBytes($menu,$menuBefore)}
        elseif(Test-Path -LiteralPath $menu){Remove-Item -LiteralPath $menu}
        if($keyExisted){Restore-UsbValues $bindings $metaBefore}
        elseif(Test-Path -LiteralPath $key){Remove-Item -LiteralPath $key}
    }
    if($published){Move-Item -LiteralPath $final -Destination $stage}
    if($backup -and (Test-Path -LiteralPath $backup)){
        Move-Item -LiteralPath $backup -Destination $final
    }
    throw
} finally {
    $cleanup=@($stage)
    if($complete){$cleanup+=@($backup)}
    foreach($dir in $cleanup){if($dir -and (Test-Path -LiteralPath $dir) -and (Split-Path ([IO.Path]::GetFullPath($dir))) -eq $root){Remove-Item -LiteralPath $dir -Recurse -Force}}
}
Write-Host "Installed $final\WiredCast.exe"
