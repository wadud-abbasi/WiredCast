param([switch]$EnableUsbService,[switch]$DisableUsbService)
$ErrorActionPreference='Stop'
if($EnableUsbService -and $DisableUsbService){throw 'Choose one USB service setting.'}
$serviceOption=if($EnableUsbService){' -EnableUsbService'}elseif($DisableUsbService){' -DisableUsbService'}else{''}
if(![Environment]::Is64BitOperatingSystem){throw 'WiredCast requires 64-bit Windows.'}
$admin=([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if(!$admin){
    $p=Start-Process "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -Verb RunAs -ArgumentList ('-NoProfile -ExecutionPolicy RemoteSigned -File "'+$PSCommandPath+'"'+$serviceOption) -Wait -PassThru
    exit $p.ExitCode
}
$root=Join-Path $env:ProgramW6432 'WiredCast'
$final=Join-Path $root '1.0.3'
$legacy=@('1.0.2','1.0.1','1.0.0','0.4.0','0.3.0') | ForEach-Object {Join-Path $root $_}
$key='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WiredCast'
$registered=(Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue).InstallLocation
$upgrade=if($registered -in $legacy){$registered}
New-Item -ItemType Directory -Force $root | Out-Null
if(Get-Process WiredCast,iPadKVM,KVM -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'KVM' -or $_.Path -eq "$final\kvm\KVM.exe" -or $_.Path -eq "$upgrade\kvm\KVM.exe" }){throw 'Close WiredCast and exit KVM from the notification area before installing.'}
. "$PSScriptRoot\scripts\UsbService.ps1"
$serviceDir=if($upgrade){$upgrade}else{$final}
$oldService=Get-WiredCastService $serviceDir
foreach($installedPath in @($root,$final)+$legacy){
    if((Test-Path -LiteralPath $installedPath) -and ((Get-Item -LiteralPath $installedPath).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw 'WiredCast installation directory cannot be a link.'
    }
}
$stage=Join-Path $root ('stage-'+[Guid]::NewGuid().ToString('N'))
$backup=$null
$complete=$false
$createdRules=@()
$redirectedRules=@{}
$published=$false
$menu=Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'WiredCast.lnk'
$menuBefore=if(Test-Path -LiteralPath $menu){,([IO.File]::ReadAllBytes($menu))}
$keyExisted=Test-Path -LiteralPath $key
$metadataTouched=$false
$run='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$autorun='"'+$final+'\WiredCast.exe" --background'
$startupTouched=$false
. "$PSScriptRoot\scripts\UsbState.ps1"
$meta=@{DisplayName='WiredCast';DisplayVersion='1.0.3';InstallLocation=$final;DisplayIcon="$final\WiredCast.exe";UninstallString=('powershell.exe -NoProfile -File "'+$final+'\Uninstall.ps1"')}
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
            if($program -in @($legacy | ForEach-Object {Join-Path $_ 'AirPlay\uxplay.exe'})){
                $redirectedRules[$rule]=$program
                $existing | Get-NetFirewallApplicationFilter | Set-NetFirewallApplicationFilter -Program $opts.Program
            }elseif($program -ne $opts.Program){throw "Firewall rule $rule already belongs to another application."}
        }else{
            New-NetFirewallRule -Name $rule -DisplayName "WiredCast AirPlay ($proto)" @opts | Out-Null
            $createdRules+=$rule
        }
    }
    if(!(Test-Path -LiteralPath $run)){New-Item -Path $run -Force | Out-Null}
    $startBindings=@(foreach($name in 'WiredCast','WiredCast.iPadKVM'){,@($run,$name)})
    $startBefore=Get-Snapshot $startBindings
    $entries=Get-ItemProperty -LiteralPath $run
    $startupTouched=$true
    if(!$backup -or !(Test-Path -LiteralPath "$backup\docs\source\src\Dashboard.cs")){
        New-ItemProperty -LiteralPath $run -Name WiredCast -PropertyType String -Value $autorun -Force | Out-Null
    }
    if($entries.'WiredCast.iPadKVM' -like "*\WiredCast\*\iPadKVM\iPadKVM.exe*"){
        Remove-ItemProperty -LiteralPath $run -Name 'WiredCast.iPadKVM'
    }
    # Migrate only the exact stopped service from the registered older version.
    # This is the final operation so a failed update can restore all earlier changes.
    if($DisableUsbService){Remove-WiredCastService $serviceDir}
    elseif($upgrade -and $oldService){
        $parameters='HKLM:\SYSTEM\CurrentControlSet\Services\WiredCastUsbSharing\Parameters'
        if((Get-ItemProperty -LiteralPath $parameters).AllowedSid -ne [Security.Principal.WindowsIdentity]::GetCurrent().User.Value){
            throw 'The installed sharing service belongs to another Windows account.'
        }
        $newBinary='"'+(Join-Path $final 'WiredCast.UsbSharing.exe')+'"'
        $change=Invoke-CimMethod -InputObject $oldService -MethodName Change -Arguments @{PathName=$newBinary}
        if($change.ReturnValue -ne 0){throw "USB service update failed ($($change.ReturnValue))."}
    }elseif($EnableUsbService){Install-WiredCastService $final}
    $complete=$true
    try {
        . "$final\SignIn.ps1"
        Set-WiredCastSignInTask $final -PreviousDirectory $upgrade
    } catch {
        Write-Warning "Fast sign-in is unavailable. Windows Startup apps will start WiredCast. $($_.Exception.Message)"
    }
} catch {
    if($startupTouched){Restore-UsbValues $startBindings $startBefore}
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
    if($complete){
        $cleanup+=@($backup)
        if($upgrade -and $upgrade -in $legacy -and (Test-Path -LiteralPath "$upgrade\WiredCast.exe") -and
           (Test-Path -LiteralPath "$upgrade\Uninstall.ps1")){$cleanup+=@($upgrade)}
    }
    foreach($dir in $cleanup){if($dir -and (Test-Path -LiteralPath $dir) -and (Split-Path ([IO.Path]::GetFullPath($dir))) -eq $root){Remove-Item -LiteralPath $dir -Recurse -Force}}
}
Write-Host "Installed $final\WiredCast.exe"
