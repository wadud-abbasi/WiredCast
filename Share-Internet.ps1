param([switch]$Off,[string]$UpstreamId="")
$ErrorActionPreference='Stop'
$stateDir=Join-Path $env:ProgramData 'WiredCast'
$stateFile=Join-Path $stateDir 'sharing.json'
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
            if($errorCode -ne -2147220991){throw} # EVENT_E_ALL_SUBSCRIBERS_FAILED
        }
        Start-Sleep -Seconds $attempt
        $observed=(Read-Roles)[$Name]
        if($observed -and ([bool]$observed.SharingEnabled) -eq $Enable -and (!$Enable -or $observed.SharingConnectionType -eq $Role)){return}
    }
    throw "Windows ICS could not confirm role $Role on $Name after three attempts. Check SharedAccess and COM+ Event System."
}
if($Off -and !(Test-Path -LiteralPath $stateFile)){return}
$map=Read-Roles
if($Off){
    if(Test-Path $stateFile){
        $saved=Get-Content $stateFile -Raw | ConvertFrom-Json
        foreach($entry in @(@($saved.PrivateId,1),@($saved.PublicId,0))){
            $adapter=Get-NetAdapter -IncludeHidden | Where-Object {([string]$_.InterfaceGuid).Trim('{}') -eq ([string]$entry[0]).Trim('{}')} | Select-Object -First 1
            if($adapter -and $map[$adapter.Name].SharingEnabled -and $map[$adapter.Name].SharingConnectionType -eq $entry[1]){Set-Role $adapter.Name $entry[1] $false}
        }
        Remove-Item -LiteralPath $stateFile
    }
    return
}
$usb=@(Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_.+&CDC_0D&MI_02\\'})
if($usb.Count -ne 1){throw 'USB networking mode is required. No single active iPad CDC-NCM network interface was found.'}
$private=$usb[0]
$uplinks=@(Get-NetAdapter -Physical | Where-Object {$_.Status -eq 'Up' -and (!$UpstreamId -or ([guid]$_.InterfaceGuid -eq [guid]$UpstreamId))} | Select-Object -ExpandProperty ifIndex)
$up=Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' | Where-Object {$_.InterfaceIndex -ne $private.ifIndex -and $_.InterfaceIndex -in $uplinks} | Sort-Object {$_.RouteMetric+$_.InterfaceMetric} | Select -First 1
if(!$up){throw 'No upstream IPv4 gateway.'}
$public=Get-NetAdapter -InterfaceIndex $up.InterfaceIndex
if(!$map[$public.Name] -or !$map[$private.Name]){throw 'ICS cannot access both selected adapters.'}
if($map[$private.Name].SharingEnabled -and $map[$private.Name].SharingConnectionType -eq 1 -and $map[$public.Name].SharingEnabled -and $map[$public.Name].SharingConnectionType -eq 0){return}
if(@($map.Values | Where-Object SharingEnabled).Count){throw 'Another Windows sharing configuration is active. No changes made.'}
$enabled=@()
try {
    $enabled+=,[pscustomobject]@{Name=$public.Name;Role=0};Set-Role $public.Name 0 $true
    $enabled+=,[pscustomobject]@{Name=$private.Name;Role=1};Set-Role $private.Name 1 $true
    New-Item -ItemType Directory -Force $stateDir | Out-Null
    @{PublicId=[string]$public.InterfaceGuid;PrivateId=[string]$private.InterfaceGuid;Upstream=$public.Name;Downstream=$private.Name} | ConvertTo-Json | Set-Content $stateFile
    $end=(Get-Date).AddSeconds(15)
    do{
        $address=Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object {$_.AddressState -eq 'Preferred' -and $_.IPAddress -notlike '169.254.*'}
        if($address){break}
        Start-Sleep 1
    }while((Get-Date) -lt $end)
    if(!$address){throw 'ICS roles were enabled but the USB adapter received no usable host IPv4 address.'}
} catch {
    [array]::Reverse($enabled)
    foreach($entry in $enabled){Set-Role $entry.Name $entry.Role $false}
    if(Test-Path $stateFile){Remove-Item -LiteralPath $stateFile}
    throw
}
