param([string]$Output=(Join-Path (Split-Path $PSScriptRoot) 'docs\images'))
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dir=Join-Path ([IO.Path]::GetTempPath()) ('WiredCast-Docs-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files=(Get-ChildItem "$root\src\*.cs" -Exclude Setup.cs,UsbDhcp.cs,ModeTool.cs,UsbPort.cs).FullName
$files+=(Get-ChildItem "$root\kvm\*.cs").FullName
& $compiler /nologo /codepage:65001 /platform:x64 /define:PANEL_TEST /main:PanelShots /reference:System.Web.Extensions.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll "/out:$dir\WiredCast.exe" $files "$PSScriptRoot\PanelShots.cs" "$PSScriptRoot\DashboardFlow.cs"
if($LASTEXITCODE){throw 'Panel test compilation failed'}
try {
    & "$dir\WiredCast.exe" --test-restart
    if($LASTEXITCODE){throw 'Restart launcher failed'}
    $deadline=(Get-Date).AddSeconds(8)
    $marker=Join-Path $dir 'restarted.txt'
    while(!(Test-Path $marker) -and (Get-Date) -lt $deadline){Start-Sleep -Milliseconds 100}
    if(!(Test-Path $marker) -or (Get-Content $marker) -ne '--background'){throw 'Restart did not survive the original process'}
    Remove-Item -LiteralPath $marker
    Write-Host 'PASS restart launches a replacement after the old job exits'
    & "$dir\WiredCast.exe" $Output
    if($LASTEXITCODE){throw 'Panel test failed'}
} finally {
    Remove-Item -LiteralPath "$dir\WiredCast.exe"
    [IO.Directory]::Delete($dir,$false)
}
