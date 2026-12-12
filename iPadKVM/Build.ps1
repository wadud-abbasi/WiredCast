param([string]$Output=(Join-Path $PSScriptRoot 'bin'),[switch]$Test)
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force $Output | Out-Null
$cs=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source=(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs').FullName
foreach($target in 'ipadbridge','iPadKVM'){
    $kind=if($target -eq 'ipadbridge'){'exe'}else{'winexe'}
    & $cs /nologo /codepage:65001 /platform:x64 /optimize+ /reference:System.Web.Extensions.dll /reference:System.Management.dll "/target:$kind" "/out:$Output\$target.exe" $source
    if($LASTEXITCODE){throw "Compilation failed for $target"}
}
Get-ChildItem -LiteralPath $PSScriptRoot -File -Include '*' | Where-Object { $_.Extension -in '.py','.md','.txt','.json','.LICENSE' -or $_.Name -in 'Setup-Transport.ps1','Diagnostics.ps1' } | Copy-Item -Destination $Output -Force
foreach($folder in 'licenses','docs'){
    New-Item -ItemType Directory -Force "$Output\$folder" | Out-Null
    Copy-Item -Path "$PSScriptRoot\$folder\*" -Destination "$Output\$folder" -Force
}
if($Test){
    & "$Output\ipadbridge.exe" self-test
    if($LASTEXITCODE){throw 'Self-test failed'}
    $python=Join-Path $env:LOCALAPPDATA 'WiredCast\iPadKVM\runtime\Scripts\python.exe'
    if(Test-Path $python){& $python -B "$PSScriptRoot\test_bridge.py"}
    else{& py -3.12 -B "$PSScriptRoot\test_bridge.py"}
    if($LASTEXITCODE){throw 'Transport tests failed'}
}
