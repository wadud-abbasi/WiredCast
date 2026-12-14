$root=Split-Path -Parent $PSScriptRoot
$ErrorActionPreference='Stop'
. "$root\scripts\UsbState.ps1"
$id=[Guid]::NewGuid().ToString('N')
$path="HKCU:\Software\WiredCast-Regression-$id"
$exe=Join-Path ([IO.Path]::GetTempPath()) "WiredCast-Regression-$id.exe"
try {
    New-Item -Path $path | Out-Null
    New-ItemProperty -LiteralPath $path -Name Absent -PropertyType String -Value 'temporary' | Out-Null
    $bindings=@(@($path,'Absent'),@($path,'Filters'),@($path,'Config'),@($path,'Bytes'))
    $snapshot='[{"Present":false,"Data":null,"Type":{}},{"Present":true,"Data":["AppleLowerFilter"],"Type":"MultiString"},{"Present":true,"Data":4,"Type":"DWord"},{"Present":true,"Data":[2,0,0],"Type":"Binary"}]'
    Restore-UsbValues $bindings $snapshot
    Restore-UsbValues $bindings $snapshot
    $key=Get-Item -LiteralPath $path
    if($key.GetValueNames() -contains 'Absent' -or $key.GetValueKind('Filters') -ne 'MultiString' -or
        ($key.GetValue('Filters') -join ',') -ne 'AppleLowerFilter' -or $key.GetValueKind('Config') -ne 'DWord' -or
        $key.GetValue('Config') -ne 4 -or $key.GetValueKind('Bytes') -ne 'Binary' -or ($key.GetValue('Bytes') -join ',') -ne '2,0,0'){
        throw 'Registry rollback did not reproduce the saved types and values.'
    }
    $invalid=$snapshot.Replace('"DWord"','["DWord","Binary"]')
    $rejected=$false
    try {Restore-UsbValues $bindings $invalid}catch{$rejected=$true}
    if(!$rejected){throw 'Array-valued registry property type accepted.'}
    Write-Host 'PASS typed driver snapshot restore, second restore, and invalid kind rejection'
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /main:ReceiverRegression /reference:System.Web.Extensions.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll "/out:$exe" "$root\src\Settings.cs" "$root\src\Recovery.cs" "$root\src\Bonjour.cs" "$root\src\Capture.cs" "$root\Tests\ReceiverRegression.cs" "$root\Tests\DhcpRegression.cs" "$root\src\UsbDhcp.cs" "$root\src\WiredCast.cs" "$root\src\Dashboard.cs" "$root\src\UsbSharing.cs" "$root\src\NetworkStatus.cs" "$root\kvm\FileShelf.cs" "$root\kvm\ScreenSession.cs" "$root\src\Version.cs"
    if($LASTEXITCODE){throw 'Could not compile receiver regression tests.'}
    & $exe
    if($LASTEXITCODE){throw 'Receiver regressions failed.'}
}finally{
    if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
