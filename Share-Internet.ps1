param([switch]$Off)
$ErrorActionPreference='Stop'
$stateDir=Join-Path $env:ProgramData 'WiredCast'
$stateFile=Join-Path $stateDir 'sharing.json'
$manager=New-Object -ComObject HNetCfg.HNetShare
$map=@{}
foreach($conn in $manager.EnumEveryConnection()) {
    $props=$manager.NetConnectionProps($conn)
    $map[$props.Name]=$manager.INetSharingConfigurationForINetConnection($conn)
}
if($Off){
    if(Test-Path $stateFile){
        $saved=Get-Content $stateFile -Raw | ConvertFrom-Json
        foreach($entry in @(@($saved.PrivateId,1),@($saved.PublicId,0))){
            $adapter=Get-NetAdapter -IncludeHidden | Where-Object {([string]$_.InterfaceGuid).Trim('{}') -eq ([string]$entry[0]).Trim('{}')} | Select-Object -First 1
            if($adapter -and $map[$adapter.Name].SharingEnabled -and $map[$adapter.Name].SharingConnectionType -eq $entry[1]){$map[$adapter.Name].DisableSharing()}
        }
        Remove-Item -LiteralPath $stateFile
    }
    return
}
$usb=@(Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match '^USB\\VID_05AC&PID_.+&CDC_0D&MI_02\\'})
if($usb.Count -ne 1){throw 'USB networking mode is required. No single active iPad CDC-NCM network interface was found.'}
$private=$usb[0]
$up=Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' | Where-Object {$_.InterfaceIndex -ne $private.ifIndex} | Sort-Object {$_.RouteMetric+$_.InterfaceMetric} | Select -First 1
if(!$up){throw 'No upstream IPv4 gateway.'}
$public=Get-NetAdapter -InterfaceIndex $up.InterfaceIndex
if(!$map[$public.Name] -or !$map[$private.Name]){throw 'ICS cannot access both selected adapters.'}
if($map[$private.Name].SharingEnabled -and $map[$private.Name].SharingConnectionType -eq 1 -and $map[$public.Name].SharingEnabled -and $map[$public.Name].SharingConnectionType -eq 0){return}
if(@($map.Values | Where-Object SharingEnabled).Count){throw 'Another Windows sharing configuration is active. No changes made.'}
$enabled=@()
try {
    $map[$public.Name].EnableSharing(0);$enabled+=@($map[$public.Name])
    $map[$private.Name].EnableSharing(1);$enabled+=@($map[$private.Name])
    New-Item -ItemType Directory -Force $stateDir | Out-Null
    @{PublicId=[string]$public.InterfaceGuid;PrivateId=[string]$private.InterfaceGuid;Upstream=$public.Name;Downstream=$private.Name} | ConvertTo-Json | Set-Content $stateFile
    Restart-NetAdapter -Name $private.Name -Confirm:$false
} catch {
    foreach($cfg in $enabled){if($cfg.SharingEnabled){$cfg.DisableSharing()}}
    if(Test-Path $stateFile){Remove-Item -LiteralPath $stateFile}
    throw
}
