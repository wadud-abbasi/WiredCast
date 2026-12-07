param([ValidateSet('Network','Capture')]$Mode='Network')
$ErrorActionPreference='Stop'
$backup='HKLM:\SOFTWARE\WiredCast\UsbMode'
function Device {
    $devices=@(Get-PnpDevice -PresentOnly | Where-Object InstanceId -match '^USB\\VID_05AC&PID_12AB\\[^\\]+$')
    if($devices.Count -ne 1){throw 'Connect exactly one supported iPad (USB product 12AB).'}
    $devices[0]
}
function Bindings($d){
    $key="HKLM:\SYSTEM\CurrentControlSet\Enum\$($d.InstanceId)"
    $driver=(Get-ItemProperty -LiteralPath $key).Driver
    if($driver -notmatch '^\{88bae032-5a81-49f0-bc3d-a4ff138216d6\}\\\d{4}$'){throw 'Unexpected iPad composite driver. No changes made.'}
    @(@("HKLM:\SYSTEM\CurrentControlSet\Control\Class\$driver",'EnumeratorClass'),@($key,'LowerFilters'),@("$key\Device Parameters",'OriginalConfigurationValue'),@("$key\Device Parameters",'AltConfigurationValue'))
}
function Save-State($d,$bindings){
    if(Test-Path $backup){if((Get-ItemProperty $backup).Device -ne $d.InstanceId){throw 'Restore the previous iPad first.'};return}
    $values=foreach($pair in $bindings){
        $key=Get-Item -LiteralPath $pair[0];$name=$pair[1];$exists=$key.GetValueNames() -contains $name
        [pscustomobject]@{Present=$exists;Data=$key.GetValue($name);Type=if($exists){$key.GetValueKind($name).ToString()}}
    }
    New-Item -Force $backup | Out-Null
    New-ItemProperty $backup Device -Value $d.InstanceId | Out-Null
    New-ItemProperty $backup Values -Value (ConvertTo-Json -InputObject @($values) -Compress) | Out-Null
}
function Restore-State($d,$bindings){
    if(!(Test-Path $backup)){return}
    $s=Get-ItemProperty $backup
    if($s.Device -ne $d.InstanceId){throw 'Reconnect the iPad used to start sharing.'}
    $values=@($s.Values | ConvertFrom-Json)
    for($i=0;$i -lt $bindings.Count;$i++){
        $pair=$bindings[$i];$v=$values[$i]
        if($v.Present){$value=$v.Data;if($v.Type -eq 'MultiString'){$value=[string[]]$value};if($v.Type -eq 'Binary'){$value=[byte[]]$value}
            New-ItemProperty -LiteralPath $pair[0] -Name $pair[1] -PropertyType $v.Type -Value $value -Force | Out-Null
        }elseif((Get-Item -LiteralPath $pair[0]).GetValueNames() -contains $pair[1]){Remove-ItemProperty -LiteralPath $pair[0] -Name $pair[1]}
    }
    Remove-Item -LiteralPath $backup
}
function Replug($id){
    Write-Host 'Unplug the iPad for five seconds, reconnect it unlocked, then leave it connected.'
    $end=(Get-Date).AddMinutes(3)
    while((Get-PnpDevice -PresentOnly -InstanceId $id -ErrorAction SilentlyContinue) -and (Get-Date) -lt $end){Start-Sleep -Milliseconds 500}
    if((Get-Date) -ge $end){throw 'Timed out waiting for unplug.'}
    do{Start-Sleep 1;$connected=Get-PnpDevice -PresentOnly -InstanceId $id -ErrorAction SilentlyContinue}while(!$connected -and (Get-Date) -lt $end)
    if(!$connected){throw 'Timed out waiting for reconnect.'}
    Start-Sleep 2
}
try{
    $d=Device;$bindings=Bindings $d
    if($Mode -eq 'Capture'){
        & "$PSScriptRoot\Share-Internet.ps1" -Off
        Restore-State $d $bindings
        if($d.Problem -eq 'CM_PROB_DISABLED'){
            Enable-PnpDevice -InstanceId $d.InstanceId -Confirm:$false
        }
        Replug $d.InstanceId
        Write-Host 'Select USB-C and enable USB capture in WiredCast.'
    }else{
        $nic=Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'}
        if(!$nic){
            Save-State $d $bindings
            try{
                New-ItemProperty -LiteralPath $bindings[0][0] -Name EnumeratorClass -PropertyType Binary -Value ([byte[]](2,0,0)) -Force | Out-Null
                $lower=@((Get-ItemProperty -LiteralPath $bindings[1][0]).LowerFilters | Where-Object {$_ -and $_ -ne 'AppleLowerFilter'})
                if($lower.Count){New-ItemProperty -LiteralPath $bindings[1][0] -Name LowerFilters -PropertyType MultiString -Value $lower -Force | Out-Null}
                else {Remove-ItemProperty -LiteralPath $bindings[1][0] -Name LowerFilters -ErrorAction SilentlyContinue}
                $params=$bindings[2][0]
                New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value 2 -Force | Out-Null
                New-ItemProperty -LiteralPath $params -Name AltConfigurationValue -PropertyType DWord -Value 0 -Force | Out-Null
                Replug $d.InstanceId
                New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value 4 -Force | Out-Null
                New-ItemProperty -LiteralPath $params -Name AltConfigurationValue -PropertyType DWord -Value 2 -Force | Out-Null
                & "$PSScriptRoot\WiredCast.UsbMode.exe" network
                if($LASTEXITCODE){throw 'iPad did not accept networking mode.'}
                $end=(Get-Date).AddSeconds(40)
                do{Start-Sleep 1;$nic=Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'}}while(!$nic -and (Get-Date) -lt $end)
                if(!$nic){throw 'The USB Ethernet driver did not start.'}
            }catch{Restore-State $d $bindings;throw}
        }
        & "$PSScriptRoot\Share-Internet.ps1"
        Write-Host 'Open Control Center on the iPad and choose WiredCast in Screen Mirroring.'
    }
}catch{Write-Host $_.Exception.Message;Read-Host 'Press Enter to close';exit 1}
