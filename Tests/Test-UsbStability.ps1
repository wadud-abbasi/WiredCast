param([ValidateRange(1,1440)][int]$Minutes=30)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
$usb=@(Get-NetAdapter | Where-Object {$_.Status -eq 'Up' -and $_.PnPDeviceId -match '^USB\\VID_05AC&PID_12AB.+&CDC_0D&MI_02\\'})
if($usb.Count -ne 1){throw 'Expected one active iPad CDC-NCM adapter.'}
$addresses=@((Get-NetIPAddress -InterfaceIndex $usb[0].ifIndex).IPAddress)
$receiver=Get-Process WiredCast
$engine=@(Get-Process uxplay | Where-Object {$_.Path -eq (Join-Path (Split-Path $receiver.Path) 'AirPlay\uxplay.exe')})
if($engine.Count -ne 1){throw 'Expected one UxPlay child from this installation.'}
$window=[Windows.Automation.AutomationElement]::FromHandle($receiver.MainWindowHandle)
$watch=[Diagnostics.Stopwatch]::StartNew()
$lastReport=-60
$previous=0
$lastAdvance=0
while($true){
    if($receiver.HasExited -or $engine[0].HasExited){throw 'The receiver process changed.'}
    $sessions=@(Get-NetTCPConnection -OwningProcess $engine[0].Id -State Established -ErrorAction SilentlyContinue)
    if(!$sessions.Count -or @($sessions | Where-Object {$_.LocalAddress -notin $addresses}).Count){throw 'No exclusive USB AirPlay connection.'}
    $controls=$window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
    $status=$controls | ForEach-Object {$_.Current.Name} | Where-Object {$_ -like '*AirPlay over USB-C*' -and $_ -match 'Video: .+? ([\d,]+) frames'} | Select-Object -First 1
    if(!$status -or $status -notmatch 'Video: .+? ([\d,]+) frames'){throw 'USB preview stopped reporting frames.'}
    $frames=[long]($Matches[1].Replace(',',''))
    $seconds=$watch.Elapsed.TotalSeconds
    if($frames -lt $previous){throw 'Frame counter restarted.'}
    if($frames -gt $previous){$lastAdvance=$seconds}
    if($seconds-$lastAdvance -gt 35){throw 'Frame counter did not advance for 35 seconds.'}
    $previous=$frames
    if($seconds-$lastReport -ge 60 -or $seconds -ge 60*$Minutes){
        '{0:o} {1:N0}s ifIndex={2} connections={3} frames={4}' -f (Get-Date),$seconds,$usb[0].ifIndex,$sessions.Count,$frames
        $lastReport=$seconds
    }
    if($seconds -ge 60*$Minutes){break}
    Start-Sleep -Seconds 4
}
