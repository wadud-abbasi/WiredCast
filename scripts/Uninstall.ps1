$ErrorActionPreference='Stop'
$admin=([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if(!$admin){$p=Start-Process powershell.exe -Verb RunAs -ArgumentList ('-NoProfile -File "'+$PSCommandPath+'"') -Wait -PassThru;exit $p.ExitCode}
$root=Join-Path $env:ProgramW6432 'WiredCast'
$dir=Join-Path $root '0.4.0'
if([IO.Path]::GetFullPath($PSScriptRoot) -ne $dir){throw 'Run the installed uninstaller from Windows Installed apps.'}
if(Get-Process WiredCast,iPadKVM -ErrorAction SilentlyContinue){throw 'Close WiredCast and exit iPadKVM before uninstalling.'}
if(Test-Path -LiteralPath 'HKLM:\SOFTWARE\WiredCast\UsbMode'){
    & "$dir\InternetMode.ps1" -Mode Restore
}else{
    if(Test-Path -LiteralPath "$dir\WinNat.ps1"){& "$dir\WinNat.ps1" -Action Stop}
    if(Test-Path -LiteralPath "$dir\Share-Internet.ps1"){& "$dir\Share-Internet.ps1" -Off}
}
foreach($proto in 'TCP','UDP'){Get-NetFirewallRule -Name "WiredCast-AirPlay-$proto" -ErrorAction SilentlyContinue | Remove-NetFirewallRule}
$link=Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'WiredCast.lnk'
if(Test-Path -LiteralPath $link){Remove-Item -LiteralPath $link}
Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WiredCast' -Recurse -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $dir -Recurse -Force
if(!(Get-ChildItem -LiteralPath $root -Force)){Remove-Item -LiteralPath $root}
