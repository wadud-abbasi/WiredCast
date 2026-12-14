param([string]$Output=(Join-Path $env:LOCALAPPDATA 'WiredCast\Releases'),[string]$AirPlayHost=(Join-Path $PSScriptRoot 'WiredCast.AirPlayHost.exe'))
$ErrorActionPreference='Stop'
$work=Join-Path $Output ('1.0.2-'+[guid]::NewGuid().ToString('N'))
$package=Join-Path $work 'WiredCast'
$runtime=Join-Path $work 'runtime'
New-Item -ItemType Directory -Force $package | Out-Null
& "$PSScriptRoot\Build.ps1" -Output $runtime -AirPlayHost $AirPlayHost
$hostBinary=Join-Path $runtime 'AirPlay\iPhoneMirror.UxPlayHost.exe'
if((Get-FileHash $hostBinary).Hash -ne (Get-Content "$PSScriptRoot\scripts\Host.sha256").Trim()){
    throw 'Freshly built host differs from the reviewed Host.sha256.'
}
$files=git -C $PSScriptRoot ls-files --cached -- 'LICENSE' '*.cs' '*.py' '*.ps1' '*.cmd' '*.md' '*.png' '*.LICENSE' '*.sha256' '*.patch' '*.h' 'kvm/options.example.json' 'kvm/requirements.txt'
if($LASTEXITCODE){throw 'Could not enumerate package sources.'}
foreach($file in $files){
    if($file.StartsWith('.') -or !(Test-Path -LiteralPath (Join-Path $PSScriptRoot $file) -PathType Leaf)){continue}
    $target=Join-Path $package $file
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $target
}
Copy-Item -LiteralPath $hostBinary -Destination "$package\WiredCast.AirPlayHost.exe"
$hashes=@{}
$hashes.kvm=@{}
foreach($item in Get-ChildItem -File "$runtime\kvm"){
    Copy-Item -LiteralPath $item.FullName -Destination "$package\kvm" -Force
    $hashes.kvm[$item.Name]=(Get-FileHash -LiteralPath $item.FullName).Hash
}
foreach($name in 'WiredCast.exe','WiredCast.UsbMode.exe','WiredCast.UsbDhcp.exe','WiredCast.UsbSharing.exe'){
    Copy-Item -LiteralPath (Join-Path $runtime $name) -Destination $package
    $hashes[$name]=(Get-FileHash (Join-Path $runtime $name)).Hash
}
foreach($file in 'uxplay.exe','UxPlay-source.zip'){
    Copy-Item "$runtime\AirPlay\$file" "$package\$file"
    $hashes[$file]=(Get-FileHash "$package\$file").Hash
}
$hashes | ConvertTo-Json | Set-Content -Encoding ascii "$package\WiredCast.sha256"
$hostSource=Join-Path $env:LOCALAPPDATA 'WiredCast\Packages\host-source'
$corresponding=New-Item -ItemType Directory "$package\AirPlayHost-source"
foreach($name in 'UxPlayHost.cpp','WiredCastHost.cpp','IpcProtocol.h'){Copy-Item -LiteralPath (Join-Path $hostSource $name) -Destination $corresponding.FullName}
Copy-Item -LiteralPath "$runtime\LICENSE","$runtime\SOURCE.md" -Destination $corresponding.FullName
$zip=Join-Path $work 'WiredCast-1.0.2-win-x64.zip'
Compress-Archive -LiteralPath $package -DestinationPath $zip
$exe=Join-Path $work 'WiredCast-Setup-1.0.2-x64.exe'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll "/resource:$zip,WiredCast.Setup.zip" "/out:$exe" "$PSScriptRoot\src\Setup.cs" "$PSScriptRoot\src\Version.cs"
if($LASTEXITCODE){throw 'Installer compilation failed.'}
$check=Start-Process $exe -ArgumentList '--verify' -Wait -PassThru -WindowStyle Hidden
if($check.ExitCode){throw 'Embedded installer payload validation failed.'}
Get-FileHash $zip,$exe | Format-List Hash,Path
