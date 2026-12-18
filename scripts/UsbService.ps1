# Used only by the elevated installer and uninstaller. Registration is opt-in.
function Get-WiredCastService([string]$Directory) {
    $service = Get-CimInstance Win32_Service -Filter "Name='WiredCastUsbSharing'"
    if (!$service) { return }
    $expected = '"' + (Join-Path $Directory 'WiredCast.UsbSharing.exe') + '"'
    if ($service.PathName -ne $expected -or $service.StartName -ne 'LocalSystem' -or
        $service.StartMode -ne 'Manual') {
        throw 'Another service uses the WiredCast USB sharing name. No changes made.'
    }
    if ($service.State -ne 'Stopped') { throw 'Wait for the current USB connection change to finish.' }
    $service
}

function Remove-WiredCastService([string]$Directory) {
    if (!(Get-WiredCastService $Directory)) { return }
    & "$env:SystemRoot\System32\sc.exe" delete WiredCastUsbSharing | Out-Null
    if ($LASTEXITCODE) { throw 'Could not remove the USB sharing service.' }
}

function Install-WiredCastService([string]$Directory) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $path = Join-Path $Directory 'WiredCast.UsbSharing.exe'
    if ($Directory -ne (Join-Path $env:ProgramW6432 'WiredCast\1.0.3') -or
        !(Test-Path -LiteralPath $path -PathType Leaf)) { throw 'Invalid USB sharing service location.' }
    $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\WiredCastUsbSharing\Parameters'
    if (Get-WiredCastService $Directory) {
        if ((Get-ItemProperty -LiteralPath $key).AllowedSid -ne $sid) {
            throw 'The installed sharing service belongs to another Windows account.'
        }
        return
    }
    New-Service -Name WiredCastUsbSharing -DisplayName 'WiredCast USB sharing' -StartupType Manual -BinaryPathName ('"' + $path + '"') -Description 'Configures iPad USB internet sharing for the installed WiredCast receiver, then exits.' | Out-Null
    try {
        New-Item -Path $key -Force | Out-Null
        New-ItemProperty -LiteralPath $key -Name AllowedSid -Value $sid -PropertyType String -Force | Out-Null
        # SYSTEM and administrators manage the service. The installing user can
        # query status (0x04) and start (0x10), with no reconfiguration rights.
        $acl = "D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;0x14;;;$sid)"
        & "$env:SystemRoot\System32\sc.exe" sdset WiredCastUsbSharing $acl | Out-Null
        if ($LASTEXITCODE) { throw 'Could not grant access to USB sharing.' }
    } catch {
        Remove-WiredCastService $Directory
        throw
    }
}
