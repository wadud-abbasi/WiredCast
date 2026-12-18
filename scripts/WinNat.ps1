param([ValidateSet('Start','Watch','Stop')]$Action='Start',[int]$OwnerPid,[string]$UpstreamId='',[switch]$FreshAdapter)
$ErrorActionPreference='Stop'
$dir=Join-Path $env:ProgramData 'WiredCast-Network'
$state=Join-Path $dir 'winnat.json'
$lease=Join-Path $dir 'usb-lease.txt'
$name='WiredCast-iPad'
$rule='WiredCast-Private-DHCP'
$helper=Join-Path $PSScriptRoot 'WiredCast.UsbDhcp.exe'
$apple='^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'
. "$PSScriptRoot\UsbState.ps1"
function Save-StateFile($data){
    $tmp=Join-Path $dir ([guid]::NewGuid().ToString('N')+'.tmp')
    try{
        $data | ConvertTo-Json | Set-Content -Encoding UTF8 -LiteralPath $tmp
        if(Test-Path -LiteralPath $state){[IO.File]::Replace($tmp,$state,[NullString]::Value)}
        else{[IO.File]::Move($tmp,$state)}
    }finally{if(Test-Path -LiteralPath $tmp){Remove-Item -LiteralPath $tmp}}
}
function IPv4Number($ip){
    $b=([IPAddress]::Parse($ip)).GetAddressBytes()
    ([uint64]$b[0]*16777216)+([uint64]$b[1]*65536)+([uint64]$b[2]*256)+$b[3]
}
function Overlaps($left,$right){
    $a,$bits=$left.Split('/');$b,$other=$right.Split('/')
    $block=[math]::Pow(2,32-[math]::Min([int]$bits,[int]$other))
    [math]::Floor((IPv4Number $a)/$block) -eq [math]::Floor((IPv4Number $b)/$block)
}
function Restore-Nat([string]$ExpectedSession){
    $guard=New-Object Threading.Mutex($false,'Global\WiredCast.WinNatCleanup')
    $owned=$false
    try{
        try{$owned=$guard.WaitOne(15000)}catch [Threading.AbandonedMutexException]{$owned=$true}
        if(!$owned){throw 'Another USB routing cleanup is still running.'}
        Remove-OwnedNat $ExpectedSession
    }finally{if($owned){$guard.ReleaseMutex()};$guard.Dispose()}
}
function Remove-OwnedNat([string]$ExpectedSession){
    if(!(Test-Path -LiteralPath $state)){return}
    $saved=Get-Content -LiteralPath $state -Raw | ConvertFrom-Json
    if($ExpectedSession -and $saved.Session -ne $ExpectedSession){return}
    if($saved.Prefix -notmatch '^192\.168\.(22[6-9]|23[0-3])\.0/24$' -or $saved.HostAddress -ne ($saved.Prefix.Replace('.0/24','.1'))){throw 'Unexpected saved USB subnet.'}
    if($saved.DhcpPid){
        $p=Get-Process -Id $saved.DhcpPid -ErrorAction SilentlyContinue
        if($p -and $p.Path -eq $helper -and $p.StartTime.ToUniversalTime().Ticks -eq [long]$saved.DhcpStart){$p.Kill();$null=$p.WaitForExit(3000)}
    }
    $fw=Get-NetFirewallRule -Name $rule -ErrorAction SilentlyContinue
    if($fw){$fw | Remove-NetFirewallRule}
    $nat=Get-NetNat | Where-Object {$_.Name -eq $name -and $_.InternalIPInterfaceAddressPrefix -eq $saved.Prefix}
    if($nat){$nat | Remove-NetNat -Confirm:$false}
    $adapter=Get-NetAdapter -IncludeHidden | Where-Object {$_.PnPDeviceID -match $apple -and ([guid]$_.InterfaceGuid) -eq ([guid]$saved.PrivateId)} | Select-Object -First 1
    if($adapter){
        Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $saved.HostAddress -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false
        if($saved.SuspendedScope -and $adapter.Status -eq 'Up'){
            $remaining=Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
                Where-Object PrefixOrigin -eq Manual
            if(!$remaining){
                New-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $saved.SuspendedScope -PrefixLength 24 -PolicyStore ActiveStore | Out-Null
            }
        }
        if($saved.DhcpWasEnabled){Set-NetIPInterface -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -Dhcp Enabled}
    }
    if(Test-Path -LiteralPath $lease){Remove-Item -LiteralPath $lease}
    Remove-Item -LiteralPath $state
}
if($Action -eq 'Stop' -and !(Test-Path -LiteralPath $state)){return}
Open-WiredCastStateDirectory $dir
if($Action -eq 'Stop'){Restore-Nat;return}
if($Action -eq 'Watch'){
    try {
        $saved=Get-Content -LiteralPath $state -Raw | ConvertFrom-Json
        $owner=Get-Process -Id $saved.OwnerPid -ErrorAction SilentlyContinue
        if(!$owner -or $owner.StartTime.ToUniversalTime().Ticks -ne [long]$saved.OwnerStart){return}
        $null=$owner.Handle
        $deadline=[DateTime]::UtcNow.AddSeconds(90)
        while(!$owner.WaitForExit(3000)){
            if(!(Test-Path -LiteralPath $state)){return}
            $current=Get-Content -LiteralPath $state -Raw | ConvertFrom-Json
            if($current.Session -ne $saved.Session){return}
            if(!$current.Ready -and [DateTime]::UtcNow -gt $deadline){break}
            $dhcp=Get-Process -Id $saved.DhcpPid -ErrorAction SilentlyContinue
            if(!$dhcp -or $dhcp.StartTime.ToUniversalTime().Ticks -ne [long]$saved.DhcpStart){break}
            if($current.Ready -and !(Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and ([guid]$_.InterfaceGuid) -eq ([guid]$saved.PrivateId)})){break}
        }
    }finally{
        if($saved -and (Test-Path -LiteralPath $state) -and (Get-Content $state -Raw | ConvertFrom-Json).Session -eq $saved.Session){Restore-Nat $saved.Session}
    }
    return
}
$owner=Get-Process -Id $OwnerPid
if($owner.ProcessName -ne 'WiredCast'){throw 'A running WiredCast receiver must own the USB sharing session.'}
$policy=Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Network Connections' -ErrorAction SilentlyContinue
$mdm=Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\PolicyManager\current\device\WiFi' -ErrorAction SilentlyContinue
if(($policy -and $null -ne $policy.NC_ShowSharedAccessUI -and $policy.NC_ShowSharedAccessUI -eq 0) -or
   ($mdm -and $null -ne $mdm.AllowInternetSharing -and $mdm.AllowInternetSharing -eq 0)){throw 'Windows policy prohibits internet sharing.'}
if(Test-Path -LiteralPath $state){throw 'A prior WiredCast WinNAT session must be stopped first.'}
if(@(Get-NetNat).Count -or (Get-HnsNetwork | Where-Object Type -eq NAT)){throw 'An existing WinNAT network must be preserved.'}
$deadline=(Get-Date).AddSeconds(20)
do{
    $listeners=@(Get-NetUDPEndpoint -LocalPort 67 -ErrorAction SilentlyContinue)
    if(!$listeners.Count){break}
    $icsPid=(Get-CimInstance Win32_Service -Filter "Name='SharedAccess'").ProcessId
    $scope=(Get-ItemProperty 'HKLM:\SOFTWARE\WiredCast\Sharing' -ErrorAction SilentlyContinue).Transaction
    if(!$scope -or $listeners.Count -ne 1 -or $listeners[0].OwningProcess -ne $icsPid -or
        $listeners[0].LocalAddress -ne ($scope | ConvertFrom-Json).Scope -or (Get-Date) -ge $deadline){
        throw "DHCP port 67 remains occupied at $($listeners.LocalAddress) by PID $($listeners.OwningProcess)."
    }
    Start-Sleep -Milliseconds 500
}while($true)
if(Get-NetFirewallRule -Name $rule -ErrorAction SilentlyContinue){throw 'The USB DHCP firewall rule already exists.'}
$private=@(Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceID -match $apple})
if($private.Count -ne 1){throw 'Expected one active USB iPad network.'}
$private=$private[0]
$sharing=New-Object -ComObject HNetCfg.HNetShare
foreach($connection in $sharing.EnumEveryConnection()){
    $props=$sharing.NetConnectionProps($connection)
    if($props.Name -eq $private.Name -and $sharing.INetSharingConfigurationForINetConnection($connection).SharingEnabled){
        throw 'The USB interface is already used by Windows Internet Connection Sharing.'
    }
}
$route=Find-NetRoute -RemoteIPAddress 1.1.1.1 | Where-Object {$_.DestinationPrefix} | Select-Object -First 1
$public=Get-NetAdapter -Physical | Where-Object {$_.ifIndex -eq $route.InterfaceIndex -and $_.Status -eq 'Up'}
if(!$public -or $public.ifIndex -eq $private.ifIndex -or ($UpstreamId -and ([guid]$public.InterfaceGuid) -ne ([guid]$UpstreamId))){throw 'WinNAT requires the selected physical uplink to be the default route.'}
$dns=@((Get-DnsClientServerAddress -InterfaceIndex $public.ifIndex -AddressFamily IPv4).ServerAddresses | Where-Object {$_ -and $_ -notlike '127.*'} | Select-Object -First 3)
if(!$dns.Count){throw 'No IPv4 DNS server on the uplink.'}
$existing=Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object {$_.PrefixOrigin -eq 'Manual' -and $_.IPAddress -notlike '169.254.*'}
if($existing){
    $transaction=(Get-ItemProperty 'HKLM:\SOFTWARE\WiredCast\Sharing' -ErrorAction SilentlyContinue).Transaction
    if(!$transaction -or !(Test-WiredCastScope ($transaction | ConvertFrom-Json) $private.InterfaceGuid $existing)){
        throw 'Preserving existing manual USB addressing.'
    }
}
$routes=@(Get-NetRoute -AddressFamily IPv4 | Where-Object DestinationPrefix -ne '0.0.0.0/0' | Select-Object -ExpandProperty DestinationPrefix)
$routes+=@(Get-HnsNetwork | ForEach-Object {$_.Subnets.AddressPrefix} | Where-Object {$_ -match '^\d+\.'})
$prefix=226..233 | ForEach-Object {"192.168.$_.0/24"} | Where-Object {$candidate=$_;!($routes | Where-Object {Overlaps $candidate $_})} | Select-Object -First 1
if(!$prefix){throw 'No unused private USB subnet.'}
$hostAddress=$prefix.Replace('.0/24','.1')
$snapshot=[ordered]@{Session=[guid]::NewGuid().ToString('N');PrivateId=[string]$private.InterfaceGuid;PublicId=[string]$public.InterfaceGuid;Upstream=$public.Name;Prefix=$prefix;HostAddress=$hostAddress;OwnerPid=$owner.Id;OwnerStart=[string]$owner.StartTime.ToUniversalTime().Ticks;DhcpWasEnabled=((Get-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $private.ifIndex).Dhcp -eq 'Enabled')}
$snapshot.DnsServers=$dns -join ','
if($existing){$snapshot.SuspendedScope=$existing.IPAddress}
Save-StateFile $snapshot
try {
    if(Test-Path -LiteralPath $lease){Remove-Item -LiteralPath $lease}
    # A newly enumerated Mode 3 interface has already cycled. Let its first
    # DHCP exchange complete without resetting the USB network a second time.
    # Existing interfaces still need a reset before assigning the gateway.
    if(!$FreshAdapter){
        Restart-NetAdapter -InputObject $private -Confirm:$false
        $until=(Get-Date).AddSeconds(20)
        do{
            Start-Sleep -Milliseconds 400
            $live=Get-NetAdapter | Where-Object {$_.InterfaceGuid -eq $private.InterfaceGuid -and $_.Status -eq 'Up'}
        }while(!$live -and (Get-Date) -lt $until)
        if(!$live){throw 'USB adapter did not return.'}
        $private=$live
    }
    if($snapshot.SuspendedScope){
        # Keep the persistent configuration intact for capture, unplug and reboot.
        $current=Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
            Where-Object PrefixOrigin -eq Manual
        if($current){
            if(!(Test-WiredCastScope ($transaction | ConvertFrom-Json) $private.InterfaceGuid $current)){
                throw 'USB addressing changed during setup.'
            }
            Remove-NetIPAddress -InterfaceIndex $private.ifIndex -IPAddress $snapshot.SuspendedScope -PolicyStore ActiveStore -Confirm:$false
        }
    }
    New-NetIPAddress -InterfaceIndex $private.ifIndex -IPAddress $hostAddress -PrefixLength 24 -PolicyStore ActiveStore | Out-Null
    $until=(Get-Date).AddSeconds(10)
    while(!(Get-NetIPAddress -InterfaceIndex $private.ifIndex -IPAddress $hostAddress -AddressState Preferred -ErrorAction SilentlyContinue)){
        if((Get-Date) -gt $until){throw 'USB gateway address did not become preferred.'}
        Start-Sleep -Milliseconds 250
    }
    New-NetNat -Name $name -InternalIPInterfaceAddressPrefix $prefix | Out-Null
    New-NetFirewallRule -Name $rule -DisplayName 'WiredCast DHCP on the iPad cable' -Direction Inbound -Action Allow -Protocol UDP -LocalPort 67 -RemotePort 68 -InterfaceAlias $private.Name -Program $helper -Profile Any | Out-Null
    $argsLine=('{0} {1} {2} {3} {4} "{5}"' -f $private.ifIndex,$private.InterfaceGuid,$hostAddress,($dns -join ','),$owner.Id,$lease)
    $server=Start-Process $helper -ArgumentList $argsLine -PassThru -WindowStyle Hidden -RedirectStandardError "$dir\usb-dhcp-error.log"
    $snapshot.DhcpPid=$server.Id;$snapshot.DhcpStart=[string]$server.StartTime.ToUniversalTime().Ticks
    Save-StateFile $snapshot
    Start-Process "$PSHOME\powershell.exe" -WindowStyle Hidden -ArgumentList ('-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "'+$PSCommandPath+'" -Action Watch')
    $boundBy=(Get-Date).AddSeconds(3)
    while(!(Get-NetUDPEndpoint -LocalPort 67 -OwningProcess $server.Id -ErrorAction SilentlyContinue)){
        if($server.HasExited -or (Get-Date) -ge $boundBy){throw 'USB DHCP helper did not bind.'}
        Start-Sleep -Milliseconds 100
    }
    if((Get-NetAdapter -InterfaceIndex $private.ifIndex).InterfaceGuid -ne $private.InterfaceGuid){throw 'USB identity changed.'}
    $waitSeconds=if($FreshAdapter){8}else{75}
    $end=(Get-Date).AddSeconds($waitSeconds)
    while(!(Test-Path -LiteralPath $lease) -and (Get-Date) -lt $end){
        if($server.HasExited -or $owner.HasExited){throw 'USB DHCP helper or receiver exited.'}
        Start-Sleep -Milliseconds 150
    }
    if($FreshAdapter -and !(Test-Path -LiteralPath $lease)){
        # Some clients retain an old lease. Roll back only our own session
        # before retrying once with the normal reset and readiness checks.
        Restore-Nat $snapshot.Session
        if($owner.HasExited){throw 'Receiver exited before DHCP renewal.'}
        & $PSCommandPath -Action Start -OwnerPid $OwnerPid -UpstreamId $UpstreamId
        return
    }
    if(!(Test-Path -LiteralPath $lease)){throw 'No DHCP request from the iPad completed within 75 seconds.'}
    $snapshot.Ready=$true;Save-StateFile $snapshot
    Write-Host "WinNAT active on $($private.Name); DHCP acknowledged $(Get-Content $lease)."
}catch{Restore-Nat $snapshot.Session;throw}
