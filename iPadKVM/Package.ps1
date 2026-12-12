param([string]$Output=(Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference='Stop'
$stage=Join-Path ([IO.Path]::GetTempPath()) ('WiredCast-KVM-'+[guid]::NewGuid().ToString('N'))
$bundle=Join-Path $stage 'iPadKVM'
& "$PSScriptRoot\Build.ps1" -Output $bundle -Test
New-Item -ItemType Directory -Force "$bundle\source","$bundle\source\firmware",$Output | Out-Null
Get-ChildItem -LiteralPath $PSScriptRoot -File | Copy-Item -Destination "$bundle\source"
Copy-Item -LiteralPath "$PSScriptRoot\firmware\boot.py","$PSScriptRoot\firmware\code.py" -Destination "$bundle\source\firmware"
foreach($folder in 'licenses','docs'){
    Copy-Item -LiteralPath "$PSScriptRoot\$folder" -Destination "$bundle\source" -Recurse
}
$zip=Join-Path $Output 'iPadKVM-windows-x64.zip'
Compress-Archive -LiteralPath $bundle -DestinationPath $zip -Force
Expand-Archive -LiteralPath $zip -DestinationPath "$stage\verify"
foreach($file in Get-ChildItem -LiteralPath $bundle -Recurse -File){
    $relative=$file.FullName.Substring($stage.Length+1)
    if((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath "$stage\verify\$relative").Hash){throw "Archive mismatch for $relative"}
}
Get-FileHash $zip
