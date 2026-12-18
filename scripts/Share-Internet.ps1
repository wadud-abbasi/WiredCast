param([switch]$Off,[string]$UpstreamId="",[switch]$RepairForwarding,[switch]$PauseForNat)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\UsbState.ps1"
$stateDir=Join-Path $env:ProgramData 'WiredCast-Network'
Open-WiredCastStateDirectory $stateDir
$legacy=Join-Path $env:ProgramData 'WiredCast\sharing.json'
$stateFile=Join-Path $stateDir 'sharing.json'
function Trace-Ics([string]$message){
    $logs=if([Security.Principal.WindowsIdentity]::GetCurrent().IsSystem){$stateDir}else{Join-Path $env:LOCALAPPDATA 'WiredCast\Logs'}
    New-Item -ItemType Directory -Force $logs | Out-Null
    Write-WiredCastModeLog $logs ("{0:o} [ICS {1}] {2}" -f (Get-Date),$PID,$message)
}
function Read-Roles {
    $manager=New-Object -ComObject HNetCfg.HNetShare
    $roles=@{}
    foreach($conn in $manager.EnumEveryConnection()){
        $props=$manager.NetConnectionProps($conn)
        $roles[$props.Name]=$manager.INetSharingConfigurationForINetConnection($conn)
    }
    $roles
}
function Set-Role([string]$Name,[int]$Role,[bool]$Enable){
    for($attempt=1;$attempt -le 3;$attempt++){
        $entry=(Read-Roles)[$Name]
        if(!$entry){throw "Windows ICS cannot find $Name."}
        if($entry.SharingEnabled -and $entry.SharingConnectionType -ne $Role){throw "Another ICS role is active on $Name."}
        if(([bool]$entry.SharingEnabled) -eq $Enable){return}
        try{if($Enable){$entry.EnableSharing($Role)}else{$entry.DisableSharing()}}
        catch{
            $errorCode=$_.Exception.GetBaseException().HResult
            Trace-Ics ("{0} role={1} enable={2} attempt={3} HRESULT=0x{4:X8}" -f $Name,$Role,$Enable,$attempt,$errorCode)
            if($errorCode -ne -2147220991){throw} # EVENT_E_ALL_SUBSCRIBERS_FAILED
        }
        Start-Sleep -Seconds $attempt
        $observed=(Read-Roles)[$Name]
        if($observed -and ([bool]$observed.SharingEnabled) -eq $Enable -and (!$Enable -or $observed.SharingConnectionType -eq $Role)){return}
    }
    throw "Windows ICS could not confirm role $Role on $Name after three attempts. Check SharedAccess and COM+ Event System."
}
$journal='HKLM:\SOFTWARE\WiredCast\Sharing'
function Home-Roles {
    Get-WmiObject -Namespace root\Microsoft\HomeNet -Class HNet_ConnectionProperties -ErrorAction Stop
}
function Home-Id($row){
    if($row.Connection -notmatch '\{[0-9a-fA-F-]{36}\}'){throw 'Unrecognized HomeNet connection reference.'}
    [guid]$Matches[0]
}
function Is-AbsentAppleNcm([guid]$id){
    $conn="HKLM:\SYSTEM\CurrentControlSet\Control\Network\{4d36e972-e325-11ce-bfc1-08002be10318}\{$id}\Connection"
    $pnp=(Get-ItemProperty -LiteralPath $conn -ErrorAction SilentlyContinue).PnpInstanceID
    if(!$pnp -or $pnp -notmatch '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_\d+\\'){return $false}
    $present=@(Get-PnpDevice -PresentOnly -ErrorAction Stop | Where-Object InstanceId -eq $pnp)
    return !$present.Count
}
function Write-AbsentPrivate([guid]$id,[bool]$value){
    if(!(Is-AbsentAppleNcm $id)){throw "Private adapter $id changed presence or identity. Retaining the recovery journal."}
    $row=@(Home-Roles | Where-Object {(Home-Id $_) -eq $id})
    if($row.Count -ne 1 -or $row[0].IsIcsPublic){throw "Unexpected HomeNet state for $id."}
    if([bool]$row[0].IsIcsPrivate -eq $value){return}
    $options=New-Object System.Management.PutOptions
    $options.Type='UpdateOnly'
    $row[0].IsIcsPrivate=$value
    $null=$row[0].Put($options)
    $row[0].Get()
    if([bool]$row[0].IsIcsPrivate -ne $value){throw "HomeNet did not confirm the private role change for $id."}
}
function Address-Bindings([guid]$id){
    $path="HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{$id}"
    foreach($name in 'EnableDHCP','IPAddress','SubnetMask'){, @($path,$name)}
}
function Test-UsbDhcp([string]$address){
    $service=Get-CimInstance Win32_Service -Filter "Name='SharedAccess'"
    $socket=Get-NetUDPEndpoint -LocalPort 67 -ErrorAction SilentlyContinue | Where-Object {
        $_.LocalAddress -eq $address -and $_.OwningProcess -eq $service.ProcessId
    }
    return [bool]$socket
}
function Save-Sharing($transaction){
    New-ItemProperty -Path $journal -Name Transaction -Value ($transaction | ConvertTo-Json -Depth 6 -Compress) -PropertyType String -Force | Out-Null
}
function Restore-PrivateFlag([guid]$id){
    if(Is-AbsentAppleNcm $id){Write-AbsentPrivate $id $true;return}
    $active=Get-NetAdapter | Where-Object {[guid]$_.InterfaceGuid -eq $id -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'}
    if(!$active){throw 'Original Apple interface identity could not be confirmed.'}
    Set-Role $active.Name 1 $true
}
function Undo-Sharing($saved){
    foreach($key in 'Private','Public'){
        if(!$saved."Set$key"){continue}
        $id=[guid]$saved."${key}Id"
        $adapter=Get-NetAdapter -IncludeHidden | Where-Object {([guid]$_.InterfaceGuid) -eq $id}
        if(!$adapter -and $key -eq 'Private'){Write-AbsentPrivate $id $false;continue}
        if(!$adapter){throw "Reconnect $id to restore its role."}
        Set-Role $adapter.Name ([int]($key -eq 'Private')) $false
    }
    if($saved.AddressBefore -and $saved.SetPrivate){
        $bindings=@(Address-Bindings $saved.PrivateId)
        $before=Read-UsbSnapshot $saved.AddressBefore $bindings.Count
        $adapter=Get-NetAdapter | Where-Object {([guid]$_.InterfaceGuid) -eq [guid]$saved.PrivateId}
        $presentIp=@((Get-ItemProperty $bindings[0][0]).IPAddress | Where-Object {$_ -and $_ -ne '0.0.0.0'})
        if($presentIp.Count -and ($presentIp -join ',') -ne $saved.Scope){throw 'USB addressing changed independently. Retaining the sharing journal.'}
        if($adapter -and $before[0].Data -eq 1){
            Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $saved.Scope -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false
            Set-NetIPInterface -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -Dhcp Enabled
        }
        if($adapter -and $before[0].Data -eq 0 -and $before[1].Data -contains $saved.Scope){
            if(!(Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $saved.Scope -ErrorAction SilentlyContinue)){
                New-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $saved.Scope -PrefixLength 24 | Out-Null
            }
        }
        Restore-UsbValues $bindings $saved.AddressBefore
    }
    if($saved.RefreshPublic){
        $uplink=Get-NetAdapter -IncludeHidden | Where-Object {([guid]$_.InterfaceGuid) -eq [guid]$saved.PublicId}
        if($uplink){Set-Role $uplink.Name 0 $true}
        elseif(!(Home-Roles | Where-Object {$_.IsIcsPublic -and (Home-Id $_) -eq [guid]$saved.PublicId})){
            throw 'Reconnect the original uplink to restore its public role.'
        }
    }
    foreach($id in $saved.Stale){Restore-PrivateFlag $id}
    if(Test-Path $stateFile){Remove-Item -LiteralPath $stateFile}
    # Remove the previous release's status snapshot only during a matching undo.
    if((Test-Path -LiteralPath $legacy -PathType Leaf) -and
       !((Get-Item -LiteralPath (Split-Path $legacy)).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
       !((Get-Item -LiteralPath $legacy).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        $previous=Get-Content -LiteralPath $legacy -Raw | ConvertFrom-Json
        if($previous.PrivateId -eq $saved.PrivateId -and $previous.PublicId -eq $saved.PublicId){
            Remove-Item -LiteralPath $legacy
        }
    }
    Remove-Item -LiteralPath $journal
}
if($Off){
    if(Test-Path $journal){Undo-Sharing ((Get-ItemProperty $journal).Transaction | ConvertFrom-Json)}
    elseif((Test-Path $stateFile) -or (Test-Path -LiteralPath $legacy)){throw 'Legacy sharing state exists. Restore it with the originating installed version.'}
    return
}
$map=Read-Roles
$usb=@(Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'})
if($usb.Count -ne 1){throw 'USB networking mode is required. No single active iPad CDC-NCM network interface was found.'}
$private=$usb[0]
$roles=@(Home-Roles)
$existingPublic=@($roles | Where-Object IsIcsPublic | ForEach-Object {Home-Id $_})
if($PauseForNat -and $UpstreamId -and (Test-Path $journal)){
    $saved=(Get-ItemProperty $journal).Transaction | ConvertFrom-Json
    if(Test-WiredCastHandoff $saved $UpstreamId){
        # The old dock can be missing entirely from HNetShare while HomeNet
        # still retains its public role. Leave that role and its journal intact.
        $existingPrivate=@($roles | Where-Object IsIcsPrivate | ForEach-Object {Home-Id $_})
        $moving=[guid]$saved.PrivateId -ne [guid]$private.InterfaceGuid
        $absent=$moving -and (Is-AbsentAppleNcm $saved.PrivateId)
        Assert-WiredCastHandoff $saved $private.InterfaceGuid $existingPublic $existingPrivate $absent
        $entry=$map[$private.Name]
        if(!$entry){throw 'USB network adapter is still initializing.'}
        if($entry.SharingEnabled){
            if($moving -or $entry.SharingConnectionType -ne 1 -or
               [guid]$private.InterfaceGuid -notin $existingPrivate){
                throw 'Preserving an unexpected USB sharing assignment.'
            }
            $manual=@(Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 |
                Where-Object PrefixOrigin -eq Manual)
            if($manual.Count -ne 1 -or $manual[0].IPAddress -ne $saved.Scope -or $manual[0].PrefixLength -ne 24){
                throw 'Preserving changed USB addressing.'
            }
            Trace-Ics "Suspending WiredCast private sharing on $($private.Name) for the new uplink"
            Set-Role $private.Name 1 $false
            Get-NetIPAddress -InterfaceIndex $private.ifIndex -IPAddress $saved.Scope -ErrorAction SilentlyContinue |
                Remove-NetIPAddress -Confirm:$false
        }
        return
    }
}
$uplinks=@(Get-NetAdapter -Physical | Where-Object {
    $_.Status -eq 'Up' -and $_.ifIndex -ne $private.ifIndex -and
    (!$UpstreamId -or [guid]$_.InterfaceGuid -eq [guid]$UpstreamId)
})
$routes=@(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' | Where-Object {
    $_.InterfaceIndex -in $uplinks.ifIndex -and $_.State -ne 'Dead'
} | Sort-Object {[long]$_.RouteMetric+[long]$_.InterfaceMetric},InterfaceIndex)
if(!$routes.Count){throw 'No upstream IPv4 gateway.'}
$public=$uplinks | Where-Object {([guid]$_.InterfaceGuid) -in $existingPublic -and $_.ifIndex -in $routes.InterfaceIndex} | Select-Object -First 1
if(!$public){$public=Get-NetAdapter -InterfaceIndex $routes[0].InterfaceIndex}
Trace-Ics "Sharing from $($public.Name) to $($private.Name), eligible routes $($routes.InterfaceIndex -join ',')"
if(!$map[$public.Name] -or !$map[$private.Name]){throw 'ICS cannot access both selected adapters.'}
$stale=@()
foreach($row in $roles){
    $id=Home-Id $row
    if($row.IsIcsPublic -and $id -ne [guid]$public.InterfaceGuid){throw "Preserving existing public sharing role on $id."}
    if($row.IsIcsPrivate -and $id -ne [guid]$private.InterfaceGuid){
        if(!(Is-AbsentAppleNcm $id)){throw "Preserving existing private sharing role on $id."}
        $stale+=$id.ToString()
    }
}
foreach($name in $map.Keys){
    if($map[$name].SharingEnabled -and !(($name -eq $public.Name -and $map[$name].SharingConnectionType -eq 0) -or
        ($name -eq $private.Name -and $map[$name].SharingConnectionType -eq 1))){throw "Preserving existing sharing role on $name."}
}
$publicOn=[bool]$map[$public.Name].SharingEnabled
$privateOn=[bool]$map[$private.Name].SharingEnabled
$resume=Test-Path $journal
if($resume){
    $saved=(Get-ItemProperty $journal).Transaction | ConvertFrom-Json
    if([guid]$saved.PublicId -ne [guid]$public.InterfaceGuid){throw 'The saved ICS uplink is unavailable.'}
    $moving=[guid]$saved.PrivateId -ne [guid]$private.InterfaceGuid
    if($moving -and (!$saved.SetPrivate -or !(Is-AbsentAppleNcm $saved.PrivateId))){
        throw 'The previous USB interface is still present or owned outside WiredCast.'
    }
    $readyAddress=Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
        Where-Object {$_.AddressState -eq 'Preferred' -and $_.IPAddress -eq $saved.Scope}
    if($PauseForNat){
        if(!$moving -and $saved.SetPrivate -and !$privateOn){return}
        if($moving -or !$saved.SetPrivate -or !$privateOn -or !$publicOn -or !$readyAddress){
            throw 'Cannot suspend an unowned or changed ICS assignment.'
        }
        $other=Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 | Where-Object IPAddress -ne $saved.Scope
        if($other -or $readyAddress.PrefixLength -ne 24){throw 'USB address configuration changed.'}
        Trace-Ics "Pausing owned private role on $($private.Name) for WinNAT"
        Set-Role $private.Name 1 $false
        Get-NetIPAddress -InterfaceIndex $private.ifIndex -IPAddress $saved.Scope -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false
        return
    }
    if(!$RepairForwarding -and !$moving -and $privateOn -and $publicOn -and $readyAddress -and (Test-UsbDhcp $saved.Scope)){
        Trace-Ics 'The current pair already has a live SharedAccess DHCP binding'
        return
    }
    if(!$saved.SetPrivate -and $privateOn){throw 'The existing ICS pair requires repair by its original owner.'}
    Trace-Ics 'Restoring forwarding on the reconnected USB interface with the original rollback journal'
}elseif($PauseForNat){throw 'No WiredCast ICS transaction to suspend.'}
elseif((Test-Path $stateFile) -or (Test-Path -LiteralPath $legacy)){throw 'Legacy sharing state exists. Restore it with the originating installed version.'}
$scope=(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters').ScopeAddress
if(!$scope){$scope='192.168.137.1'}
$manual=@(Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object PrefixOrigin -eq Manual)
if(($manual | Where-Object {$_.IPAddress -ne $scope -or $_.PrefixLength -ne 24})){throw 'Preserving manual IPv4 addressing on the USB adapter.'}
if(!$resume){
    $bindings=@(Address-Bindings $private.InterfaceGuid)
    $addressBefore=Get-Snapshot $bindings
    $saved=[ordered]@{PublicId=[string]$public.InterfaceGuid;PrivateId=[string]$private.InterfaceGuid;SetPublic=!$publicOn;SetPrivate=!$privateOn;Stale=$stale;Scope=$scope;AddressBefore=$addressBefore;RefreshPublic=($publicOn -and !$privateOn -and $stale.Count -gt 0)}
    New-Item -Path $journal -Force | Out-Null
    Save-Sharing $saved
}elseif($moving){
    Trace-Ics "Moving the downstream assignment from absent $($saved.PrivateId) to $($private.Name)"
    $previous=(Get-ItemProperty $journal).Transaction
    $saved.PrivateId=[string]$private.InterfaceGuid
    $saved.AddressBefore=Get-Snapshot @(Address-Bindings $private.InterfaceGuid)
    Save-Sharing $saved
}
try {
    foreach($id in $stale){Write-AbsentPrivate $id $false;Trace-Ics "Cleared confirmed absent Apple private GUID $id"}
    if($resume -and $privateOn -and $saved.SetPrivate){
        Set-Role $private.Name 1 $false
        $privateOn=$false
        $manual=@(Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object {$_.PrefixOrigin -eq 'Manual' -and $_.IPAddress -eq $scope})
    }
    if(!$privateOn -and $manual.Count){
        Trace-Ics "Temporarily releasing saved ICS scope address $scope on $($private.Name)"
        $manual | Remove-NetIPAddress -Confirm:$false
        Set-NetIPInterface -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -Dhcp Enabled
    }
    if($saved.RefreshPublic -or ($resume -and $saved.SetPublic)){
        Trace-Ics "Rebinding the selected public adapter after orphaned private assignment"
        Set-Role $public.Name 0 $false
    }
    Set-Role $public.Name 0 $true
    Set-Role $private.Name 1 $true
    New-Item -ItemType Directory -Force $stateDir | Out-Null
    @{PublicId=[string]$public.InterfaceGuid;PrivateId=[string]$private.InterfaceGuid;Upstream=$public.Name;Downstream=$private.Name} | ConvertTo-Json | Set-Content $stateFile
    $end=(Get-Date).AddSeconds(15)
    do{
        $address=Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object {$_.AddressState -eq 'Preferred' -and $_.IPAddress -notlike '169.254.*'}
        if($address -and (Test-UsbDhcp $scope)){break}
        Start-Sleep 1
    }while((Get-Date) -lt $end)
    if($scope -notin @($address.IPAddress) -or !(Test-UsbDhcp $scope)){throw 'SharedAccess did not start DHCP on the USB address.'}
    Trace-Ics "Confirmed sharing roles and DHCP listener on $scope"
} catch {
    Trace-Ics "Sharing failed: $($_.Exception.Message)"
    if($resume -and $moving){
        Set-Role $private.Name 1 $false
        Save-Sharing ($previous | ConvertFrom-Json)
        if($publicOn){Set-Role $public.Name 0 $true}
        foreach($id in $stale){Write-AbsentPrivate $id $true}
    }elseif($resume){
        if($publicOn){Set-Role $public.Name 0 $true}
        if($saved.SetPrivate){Set-Role $private.Name 1 $true}
    }else{Undo-Sharing $saved}
    throw
}
