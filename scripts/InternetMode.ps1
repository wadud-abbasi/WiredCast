param([ValidateSet('Network','Capture','Enable','Link','Restore')]$Mode='Network',[string]$UpstreamId='',[switch]$WasStreaming,[int]$OwnerPid=0,[ValidateSet('ICS','WinNAT','Auto')]$Routing='ICS')
$ErrorActionPreference='Stop'
. "$PSScriptRoot\UsbState.ps1"
$backup='HKLM:\SOFTWARE\WiredCast\UsbMode'
$logDir=Join-Path $env:LOCALAPPDATA 'WiredCast\Logs'
if([Security.Principal.WindowsIdentity]::GetCurrent().IsSystem){
    $logDir=Join-Path $env:ProgramData 'WiredCast-Network'
    Open-WiredCastStateDirectory $logDir
}
$session=[guid]::NewGuid().ToString('N').Substring(0,8)
function Trace-Step([string]$message){
    New-Item -ItemType Directory -Force $logDir | Out-Null
    Write-WiredCastModeLog $logDir ("{0:o} [{1}] {2} {3}" -f (Get-Date),$session,$Mode,$message)
}
function Start-Routing([switch]$FreshAdapter) {
    if($Mode -eq 'Link'){Trace-Step 'USB link ready for independent routing diagnostics';return}
    $journal='HKLM:\SOFTWARE\WiredCast\Sharing'
    $stateFile="$env:ProgramData\WiredCast-Network\winnat.json"
    $settings=Get-ItemProperty $journal -ErrorAction SilentlyContinue
    $preferred=$settings.PreferredNat
    $saved=if($settings.Transaction){$settings.Transaction | ConvertFrom-Json}
    $uplink=Find-NetRoute -RemoteIPAddress 1.1.1.1 | Where-Object DestinationPrefix | Select-Object -First 1
    if(!$uplink){throw 'Waiting for an internet route.'}
    $public=Get-NetAdapter -Physical | Where-Object {$_.ifIndex -eq $uplink.InterfaceIndex -and $_.Status -eq 'Up'}
    $automatic=$Routing -eq 'Auto'
    if($automatic -and !$UpstreamId){
        if(!$public -or $public.ifIndex -eq $nic.ifIndex){throw 'Waiting for a physical internet route.'}
        # Pin this attempt to the actual route. Do not let ICS prefer a
        # still-connected dock with a higher metric.
        $UpstreamId=[string]$public.InterfaceGuid
    }
    $pair="$($nic.InterfaceGuid)|$($public.InterfaceGuid)"
    $handoff=$public -and (!$UpstreamId -or [guid]$UpstreamId -eq [guid]$public.InterfaceGuid) -and
             (Test-WiredCastHandoff $saved $public.InterfaceGuid)
    if($automatic){
        $Routing=if($handoff -or ($preferred -eq $pair -and [guid]$UpstreamId -eq [guid]$public.InterfaceGuid)){'WinNAT'}else{'ICS'}
    }
    if($handoff){Trace-Step "Uplink changed to $($public.Name). Preserving the original sharing assignment."}
    if(Test-Path $stateFile){
        $old=Get-Content $stateFile -Raw | ConvertFrom-Json
        $owner=Get-Process -Id $old.OwnerPid -ErrorAction SilentlyContinue
        if($owner -and $owner.StartTime.ToUniversalTime().Ticks -eq [long]$old.OwnerStart -and $owner.Id -ne $OwnerPid){
            throw 'A different receiver owns this routing session.'
        }
        & "$PSScriptRoot\WinNat.ps1" -Action Stop
    }
    Trace-Step "Routing via $Routing"
    if($Routing -eq 'WinNAT'){
        $resumeIcs=Test-Path $journal
        try{
            if(@(Get-NetNat).Count -or (Get-HnsNetwork | Where-Object Type -eq NAT)){throw 'Preserving existing NAT.'}
            if($resumeIcs){& "$PSScriptRoot\Share-Internet.ps1" -PauseForNat -UpstreamId $UpstreamId}
            & "$PSScriptRoot\WinNat.ps1" -Action Start -OwnerPid $OwnerPid -UpstreamId $UpstreamId -FreshAdapter:$FreshAdapter
            if($resumeIcs -and !$handoff){New-ItemProperty $journal PreferredNat -Value $pair -PropertyType String -Force | Out-Null}
        }catch{
            Trace-Step "WinNAT failed: $($_.Exception.Message)"
            if($resumeIcs -and !$handoff -and !(Test-Path $stateFile)){
                & "$PSScriptRoot\Share-Internet.ps1" -UpstreamId $UpstreamId
                if($automatic){Trace-Step 'Using Safe ICS after WinNAT failure';return}
            }
            throw
        }
    }else{
        & "$PSScriptRoot\Share-Internet.ps1" -UpstreamId $UpstreamId
        if(!$automatic){Remove-ItemProperty $journal PreferredNat -ErrorAction SilentlyContinue}
    }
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
function Read-Layout {
    $line=& "$PSScriptRoot\WiredCast.UsbMode.exe" get
    if($LASTEXITCODE -or "$line" -notmatch '^Mode=([0-9.]+) Count=(\d+) Initial=(\d+) Network=(-?\d+) Valeria=(True|False)$'){
        throw "Could not identify a safe USB configuration from device descriptors. $line"
    }
    [pscustomobject]@{Mode=$Matches[1];Count=[int]$Matches[2];Initial=[int]$Matches[3];Network=[int]$Matches[4];Valeria=$Matches[5] -eq 'True'}
}
function Ensure-ParentFilter($d,$bindings){
    $key=$bindings[1][0]
    $parent=Get-ItemProperty -LiteralPath $key
    if($parent.Service -ne 'usbccgp'){throw 'Unsupported USB composite driver.'}
    $children=Get-PnpDevice -PresentOnly | Where-Object InstanceId -like 'USB\VID_05AC&PID_12AB&*'
    foreach($child in $children){
        $settings=Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Enum\$($child.InstanceId)"
        if('libusb0' -in (@($settings.UpperFilters)+@($settings.LowerFilters))){
            throw 'A child function has a libusb0 filter. Repair its driver before switching.'
        }
    }
    if('libusb0' -in (@($parent.UpperFilters)+@($parent.LowerFilters))){return}
    $service=Get-CimInstance Win32_SystemDriver -Filter "Name='libusb0'"
    $driver="$env:windir\System32\drivers\libusb0.sys"
    if(!$service -or $service.PathName -ne $driver -or $service.StartMode -eq 'Disabled' -or
       (Get-AuthenticodeSignature -LiteralPath $driver).Status -ne 'Valid'){
        throw 'Use Driver setup to install the signed libusb0 driver.'
    }
    $upper=@($parent.UpperFilters | Where-Object {$_})
    $snapshot=Get-Snapshot (,@($key,'UpperFilters'))
    if(!(Get-ItemProperty $backup).UpperBefore){
        New-ItemProperty $backup UpperBefore -Value $snapshot -PropertyType String | Out-Null
    }
    New-ItemProperty $backup UpperAttempt -Value $snapshot -PropertyType String -Force | Out-Null
    Trace-Step 'Adding installed libusb0 to the selected composite parent only'
    New-ItemProperty -LiteralPath $key -Name UpperFilters -PropertyType MultiString -Value ([string[]]($upper+'libusb0')) -Force | Out-Null
    Restart-Target $d
    $deadline=(Get-Date).AddSeconds(15)
    do{
        Start-Sleep -Milliseconds 800
        try{$null=Read-Layout;Trace-Step 'Parent filter responded to GET_MODE';return}catch{}
    }while((Get-Date) -lt $deadline)
    throw 'The parent filter did not respond after restart.'
}
function Restore-ParentFilter($bindings,$name){
    $json=(Get-ItemProperty $backup).$name
    if(!$json){return}
    $key=$bindings[1][0]
    $current=@((Get-ItemProperty $key).UpperFilters | Where-Object {$_})
    if('libusb0' -in $current){
        $remaining=@($current | Where-Object {$_ -ne 'libusb0'})
        if($remaining.Count){New-ItemProperty $key UpperFilters -PropertyType MultiString -Value ([string[]]$remaining) -Force | Out-Null}
        else{Remove-ItemProperty -LiteralPath $key -Name UpperFilters}
    }
}
function Restart-Target($d){
    $identity=@{}
    foreach($prop in Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_LocationInfo,DEVPKEY_Device_Parent,DEVPKEY_Device_Driver){
        $identity[$prop.KeyName]=$prop.Data
    }
    $location=$identity.DEVPKEY_Device_LocationInfo
    $parent=$identity.DEVPKEY_Device_Parent
    $driver=$identity.DEVPKEY_Device_Driver
    if ($d.Problem -eq 'CM_PROB_DISABLED'){throw 'The iPad is disabled. Use Enable iPad before changing USB mode.'}
    Trace-Step "Restart requested for selected composite parent"
    & pnputil.exe /restart-device $d.InstanceId | Out-Null
    if($LASTEXITCODE -ne 0){
        if(!$parent -or !$driver -or $location -notmatch '^Port_#(\d+)\.Hub_#\d+$'){throw 'Windows could not identify the individual iPad port.'}
        Trace-Step "PnP restart returned $LASTEXITCODE. Cycling verified port."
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
    Trace-Step "Exclusive lease acquired, parent problem $($d.Problem)"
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
    $location=(Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_LocationPaths).Data
    Trace-Step "Location $($location[0]), driver $((Get-ItemProperty $bindings[1][0]).Driver)"
    if($Mode -in 'Capture','Restore'){
        $saved=Get-ItemProperty $backup -ErrorAction SilentlyContinue
        if($saved -and $saved.Device -ne $d.InstanceId){throw 'Reconnect the iPad used to start sharing.'}
        & "$PSScriptRoot\WinNat.ps1" -Action Stop
        & "$PSScriptRoot\Share-Internet.ps1" -Off
        if(Test-Path $backup){
            if($Mode -eq 'Restore'){
                Restore-UsbValues $bindings $saved.Values
                Restore-ParentFilter $bindings UpperBefore
            }else{Restore-State $d $bindings}
            Restart-Target $d
            if($Mode -eq 'Restore'){Forget-State}
            else{Remove-ItemProperty $backup -Name AttemptValues,UpperAttempt -ErrorAction SilentlyContinue}
        }
        Write-Host 'Enable USB capture in WiredCast.'
    }else{
        $nic=Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'}
        if($nic){
            $layout=Read-Layout
            if($layout.Network -lt 0 -or $layout.Valeria){throw 'USB link does not have verified Mode 3 descriptors.'}
        }
        if(!$nic){
            $hadBaseline=Test-Path $backup
            Save-State $d $bindings
            $prior=Get-ItemProperty $backup
            if(!$prior.AttemptValues -and $d.Problem -eq 'CM_PROB_FAILED_START'){
                # A legacy session may have left the appended Mode 3 index selected across a bus reset.
                Restore-State $d $bindings
                Restart-Target $d
            }
            if($prior.AttemptValues){
                Restore-UsbValues $bindings $prior.AttemptValues
                Restore-ParentFilter $bindings UpperAttempt
                Remove-ItemProperty $backup UpperAttempt -ErrorAction SilentlyContinue
                Restart-Target $d
                Remove-ItemProperty $backup AttemptValues
            }
            $attempt=Get-Snapshot $bindings
            $null=Read-UsbSnapshot $attempt $bindings.Count
            New-ItemProperty $backup AttemptValues -Value $attempt -PropertyType String -Force | Out-Null
            if($WasStreaming){New-ItemProperty $backup VerifiedCaptureValues -Value $attempt -PropertyType String -Force | Out-Null}
            try{
                Ensure-ParentFilter $d $bindings
                $layout=Read-Layout
                Trace-Step "Before switch mode=$($layout.Mode) count=$($layout.Count) initial=$($layout.Initial) ncm=$($layout.Network) Valeria=$($layout.Valeria)"
                New-ItemProperty -LiteralPath $bindings[0][0] -Name EnumeratorClass -PropertyType Binary -Value ([byte[]](2,0,0)) -Force | Out-Null
                $lower=@((Get-ItemProperty -LiteralPath $bindings[1][0]).LowerFilters | Where-Object {$_ -and $_ -ne 'AppleLowerFilter'})
                if($lower.Count){New-ItemProperty -LiteralPath $bindings[1][0] -Name LowerFilters -PropertyType MultiString -Value $lower -Force | Out-Null}
                else {Remove-ItemProperty -LiteralPath $bindings[1][0] -Name LowerFilters -ErrorAction SilentlyContinue}
                $params=$bindings[2][0]
                New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value $layout.Initial -Force | Out-Null
                if((Get-Item $params).GetValueNames() -contains "AltConfigurationValue"){Remove-ItemProperty $params AltConfigurationValue}
                Restart-Target $d
                # Port cycling returns before all child PDOs finish removal and arrival.
                $stable=0
                $deadline=(Get-Date).AddSeconds(25)
                do{
                    Start-Sleep -Milliseconds 750
                    try{$layout=Read-Layout}catch{$stable=0;continue}
                    if($layout.Network -eq -1 -and !$layout.Valeria){$stable++}else{$stable=0}
                }while($stable -lt 4 -and (Get-Date) -lt $deadline)
                if($stable -lt 4){throw 'Initial USB descriptors did not settle after restart.'}
                Trace-Step "Initial mode stable, count=$($layout.Count) startupIndex=$($layout.Initial)"
                $expected=$layout.Count
                New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value $expected -Force | Out-Null
                New-ItemProperty -LiteralPath $params -Name AltConfigurationValue -PropertyType DWord -Value $layout.Initial -Force | Out-Null
                & "$PSScriptRoot\WiredCast.UsbMode.exe" network
                if($LASTEXITCODE){throw "SET_MODE 3 failed (exit $LASTEXITCODE)."}
                Trace-Step "SET_MODE 3 accepted, waiting for grouped UsbNcm function"
                $end=(Get-Date).AddSeconds(40)
                $armed=$false
                $last=''
                do{
                    Start-Sleep -Milliseconds 250
                    $adapter=Get-NetAdapter -IncludeHidden | Where-Object {$_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\' -and $_.Status -notin 'Not Present','Unknown' -and $_.Status}
                    $parentState=Get-PnpDevice -InstanceId $d.InstanceId -PresentOnly -ErrorAction SilentlyContinue
                    $status="$($parentState.Problem) / $($adapter.Status)"
                    if($status -ne $last){Trace-Step "PnP / NCM = $status";$last=$status}
                    if(!$armed -and $adapter -and $parentState.Status -eq 'OK'){
                        New-ItemProperty -LiteralPath $params -Name OriginalConfigurationValue -PropertyType DWord -Value $layout.Initial -Force | Out-Null
                        $armed=$true
                        Trace-Step "Grouped adapter found, startup index restored to $($layout.Initial)"
                    }
                    if($parentState.Problem -eq 'CM_PROB_FAILED_START'){throw 'Parent returned Code 10 during Mode 3 enumeration.'}
                    $nic=$adapter | Where-Object Status -eq 'Up'
                }while(!$nic -and (Get-Date) -lt $end)
                if(!$nic -or !$armed){throw 'The USB Ethernet driver did not start.'}
                Trace-Step "USB Ethernet up on $($nic.Name), ifIndex $($nic.ifIndex)"
                Start-Routing -FreshAdapter
                Remove-ItemProperty $backup UpperAttempt -ErrorAction SilentlyContinue
                Remove-ItemProperty $backup AttemptValues
            }catch{
                $cause=$_.Exception.Message
                Trace-Step "Restoring pre-attempt driver state after: $cause"
                Restore-UsbValues $bindings $attempt
                Restore-ParentFilter $bindings UpperAttempt
                Remove-ItemProperty $backup UpperAttempt -ErrorAction SilentlyContinue
                Restart-Target $d
                if($hadBaseline){Remove-ItemProperty $backup AttemptValues}else{Forget-State}
                throw "Network setup rolled back. $cause"
            }
        }else{Start-Routing}
        Trace-Step 'Routing setup completed'
        Write-Host 'Open Control Center on the iPad and choose WiredCast in Screen Mirroring.'
    }
}catch{
    $reason=$_.Exception.Message
    [Console]::Error.WriteLine($reason)
    New-Item -ItemType Directory -Force $logDir | Out-Null
    Write-WiredCastModeLog $logDir ("{0:o} {1} failed: {2}" -f (Get-Date),$Mode,$reason)
    exit 1
}finally{if($owned){$lease.ReleaseMutex()};$lease.Dispose()}
