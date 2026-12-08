param([ValidateSet('Network','Capture','Enable')]$Mode='Network',[string]$UpstreamId='',[switch]$WasStreaming,[int]$OwnerPid=0,[ValidateSet('ICS','WinNAT')]$Routing='ICS')
$ErrorActionPreference='Stop'
. "$PSScriptRoot\UsbState.ps1"
$backup='HKLM:\SOFTWARE\WiredCast\UsbMode'
function Start-Routing {
    if($Routing -eq 'WinNAT'){
        & "$PSScriptRoot\WinNat.ps1" -Action Start -OwnerPid $OwnerPid -UpstreamId $UpstreamId
    }else{& "$PSScriptRoot\Share-Internet.ps1" -UpstreamId $UpstreamId}
}
function Device {
    $devices=@(Get-PnpDevice -PresentOnly | Where-Object InstanceId -match '^USB\\VID_05AC&PID_12AB\\[^\\]+$')
    if($devices.Count -eq 0){throw 'Windows does not currently enumerate the supported iPad USB parent.'}
    if($devices.Count -gt 1){throw 'Multiple present iPad USB parents match. No device was selected.'}
    $devices[0]
}
function Bindings($d){
    $key="HKLM:\SYSTEM\CurrentControlSet\Enum\$($d.InstanceId)"
    $driver=(Get-ItemProperty -LiteralPath $key).Driver
    if($driver -notmatch '^\{88bae032-5a81-49f0-bc3d-a4ff138216d6\}\\\d{4}$'){throw 'Unexpected iPad composite driver. No changes made.'}
    @(@("HKLM:\SYSTEM\CurrentControlSet\Control\Class\$driver",'EnumeratorClass'),@($key,'LowerFilters'),@("$key\Device Parameters",'OriginalConfigurationValue'),@("$key\Device Parameters",'AltConfigurationValue'))
}
function Get-Snapshot($bindings){
    $values=foreach($pair in $bindings){
        $key=Get-Item -LiteralPath $pair[0];$name=$pair[1];$exists=$key.GetValueNames() -contains $name
        [pscustomobject]@{Present=$exists;Data=$key.GetValue($name);Type=if($exists){$key.GetValueKind($name).ToString()}}
    }
    ConvertTo-Json -InputObject @($values) -Compress
}
function Save-State($d,$bindings){
    if(Test-Path $backup){
        $saved=Get-ItemProperty $backup
        if($saved.Device -ne $d.InstanceId){throw 'Restore the previous iPad first.'}
        $null=Read-UsbSnapshot $saved.Values $bindings.Count
        return
    }
    $snapshot=Get-Snapshot $bindings
    New-Item -Force $backup | Out-Null
    New-ItemProperty $backup Device -Value $d.InstanceId | Out-Null
    New-ItemProperty $backup Values -Value $snapshot | Out-Null
}
function Restore-State($d,$bindings){
    if(!(Test-Path $backup)){return}
    $s=Get-ItemProperty $backup
    if($s.Device -ne $d.InstanceId){throw 'Reconnect the iPad used to start sharing.'}
    $snapshot=if($s.AttemptValues){$s.AttemptValues}elseif($s.VerifiedCaptureValues){$s.VerifiedCaptureValues}else{$s.Values}
    Restore-UsbValues $bindings $snapshot
}
function Restart-Target($d){
    $location=(Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_LocationInfo).Data
    $parent=(Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_Parent).Data
    $driver=(Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_Driver).Data
    if ($d.Problem -eq 'CM_PROB_DISABLED'){
        Enable-PnpDevice -InstanceId $d.InstanceId -Confirm:$false -ErrorAction Stop
    }
    & pnputil.exe /restart-device $d.InstanceId | Out-Null
    if($LASTEXITCODE -ne 0){
        if($location -notmatch '^Port_#(\d+)\.Hub_#\d+$'){throw 'Windows could not identify the individual iPad port.'}
        & "$PSScriptRoot\WiredCast.UsbMode.exe" cycle-port $parent ([int]$Matches[1]) $driver
        if($LASTEXITCODE){throw 'Windows could not restart the iPad or cycle its verified USB port.'}
    }
    $end=(Get-Date).AddSeconds(20)
    do {
        Start-Sleep -Milliseconds 500
        $present=Get-PnpDevice -PresentOnly -InstanceId $d.InstanceId -ErrorAction SilentlyContinue
        if($present.Status -eq 'OK'){return}
    }while((Get-Date) -lt $end)
    throw 'The iPad did not return to a ready driver state.'
}
function Forget-State {if(Test-Path $backup){Remove-Item -LiteralPath $backup}}
$lease=New-Object Threading.Mutex($false,'Global\USBMirror.UsbExclusive')
$owned=$false
try{
    try{$owned=$lease.WaitOne(0)}catch [Threading.AbandonedMutexException]{$owned=$true}
    if(!$owned){throw 'Another capture or USB mode change is active.'}
    $d=Device
    if($Mode -eq 'Enable'){
        if($d.Problem -eq 'CM_PROB_DISABLED'){Enable-PnpDevice -InstanceId $d.InstanceId -Confirm:$false}
        $end=(Get-Date).AddSeconds(15)
        do{
            $current=Get-PnpDevice -PresentOnly -InstanceId $d.InstanceId -ErrorAction SilentlyContinue
            if($current.Status -eq 'OK'){return}
            Start-Sleep -Milliseconds 400
        }while((Get-Date) -lt $end)
        throw 'The iPad did not report a ready USB driver after enabling.'
    }
    $bindings=Bindings $d
    if($Mode -eq 'Capture'){
        & "$PSScriptRoot\WinNat.ps1" -Action Stop
        & "$PSScriptRoot\Share-Internet.ps1" -Off
        Restore-State $d $bindings
        Restart-Target $d
        Forget-State
        Write-Host 'Select USB-C and enable USB capture in WiredCast.'
    }else{
        $nic=Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'}
        if(!$nic){
            $hadBaseline=Test-Path $backup
            Save-State $d $bindings
            $prior=Get-ItemProperty $backup
            if($prior.AttemptValues){
                Restore-UsbValues $bindings $prior.AttemptValues
                Restart-Target $d
                Remove-ItemProperty $backup AttemptValues
            }
            $attempt=Get-Snapshot $bindings
            $null=Read-UsbSnapshot $attempt $bindings.Count
            New-ItemProperty $backup AttemptValues -Value $attempt -PropertyType String -Force | Out-Null
            if($WasStreaming){New-ItemProperty $backup VerifiedCaptureValues -Value $attempt -PropertyType String -Force | Out-Null}
            try{
                New-ItemProperty -LiteralPath $bindings[0][0] -Name EnumeratorClass -PropertyType Binary -Value ([byte[]](2,0,0)) -Force | Out-Null
                $lower=@((Get-ItemProperty -LiteralPath $bindings[1][0]).LowerFilters | Where-Object {$_ -and $_ -ne 'AppleLowerFilter'})
                if($lower.Count){New-ItemProperty -LiteralPath $bindings[1][0] -Name LowerFilters -PropertyType MultiString -Value $lower -Force | Out-Null}
                else {Remove-ItemProperty -LiteralPath $bindings[1][0] -Name LowerFilters -ErrorAction SilentlyContinue}
                $params=$bindings[2][0]
                New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value 2 -Force | Out-Null
                New-ItemProperty -LiteralPath $params -Name AltConfigurationValue -PropertyType DWord -Value 0 -Force | Out-Null
                Restart-Target $d
                New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value 4 -Force | Out-Null
                New-ItemProperty -LiteralPath $params -Name AltConfigurationValue -PropertyType DWord -Value 2 -Force | Out-Null
                & "$PSScriptRoot\WiredCast.UsbMode.exe" network
                if($LASTEXITCODE){throw 'iPad did not accept networking mode.'}
                $end=(Get-Date).AddSeconds(40)
                do{Start-Sleep 1;$nic=Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'}}while(!$nic -and (Get-Date) -lt $end)
                if(!$nic){throw 'The USB Ethernet driver did not start.'}
                Start-Routing
                Remove-ItemProperty $backup AttemptValues
            }catch{
                $cause=$_.Exception.Message
                Restore-UsbValues $bindings $attempt
                Restart-Target $d
                if($hadBaseline){Remove-ItemProperty $backup AttemptValues}else{Forget-State}
                throw "Network setup rolled back. $cause"
            }
        }else{Start-Routing}
        Write-Host 'Open Control Center on the iPad and choose WiredCast in Screen Mirroring.'
    }
}catch{
    $reason=$_.Exception.Message
    [Console]::Error.WriteLine($reason)
    $logDir=Join-Path $env:LOCALAPPDATA 'WiredCast\Logs'
    New-Item -ItemType Directory -Force $logDir | Out-Null
    Add-Content -LiteralPath (Join-Path $logDir 'mode.log') -Value ("{0:o} {1} failed: {2}" -f (Get-Date),$Mode,$reason)
    exit 1
}finally{if($owned){$lease.ReleaseMutex()};$lease.Dispose()}
