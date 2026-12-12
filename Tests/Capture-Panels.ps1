param([string]$Output=(Join-Path (Split-Path $PSScriptRoot) 'docs\images'))
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dir=Join-Path ([IO.Path]::GetTempPath()) ('WiredCast-Docs-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files=(Get-ChildItem "$root\src\*.cs" -Exclude Setup.cs,UsbDhcp.cs,ModeTool.cs,UsbPort.cs).FullName
$files+=(Get-ChildItem "$root\iPadKVM\*.cs").FullName
& $compiler /nologo /codepage:65001 /platform:x64 /main:PanelShots /reference:System.Web.Extensions.dll /reference:System.Management.dll "/out:$dir\WiredCast.exe" $files "$PSScriptRoot\PanelShots.cs"
if($LASTEXITCODE){throw 'Panel test compilation failed'}
try {
    & "$dir\WiredCast.exe" $Output
    if($LASTEXITCODE){throw 'Panel test failed'}
} finally {
    Remove-Item -LiteralPath "$dir\WiredCast.exe"
    [IO.Directory]::Delete($dir,$false)
}
