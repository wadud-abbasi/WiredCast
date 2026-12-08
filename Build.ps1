param([string]$Output = (Join-Path $env:LOCALAPPDATA 'WiredCast\Build\0.3.0'),[switch]$UseReleaseBinaries,[string]$AirPlayHost=(Join-Path $PSScriptRoot "WiredCast.AirPlayHost.exe"))
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force $Output | Out-Null
$cache=Join-Path $env:LOCALAPPDATA 'WiredCast\Packages'
New-Item -ItemType Directory -Force $cache | Out-Null
function Get-Package($name,$url,$sha) {
    $file=Join-Path $cache $name
    if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -ne $sha) {
        $tmp=Join-Path $cache ([Guid]::NewGuid().ToString()+'.tmp')
        try {
            & curl.exe --fail --location --silent --show-error $url --output $tmp
            if ($LASTEXITCODE -or (Get-FileHash $tmp).Hash -ne $sha) {throw "Download verification failed for $name"}
            Move-Item -LiteralPath $tmp -Destination $file -Force
        } finally {if(Test-Path $tmp){Remove-Item -LiteralPath $tmp}}
    }
    return $file
}
$usb=Get-Package 'USBMirror-0.4.1-win-x64.exe' 'https://github.com/elghifari/USBMirror/releases/download/v0.4.1/USBMirror-0.4.1-win-x64.exe' '82dbdbf17fb0bbbcfec1598e19b1dd758d7475596e3385e7d44b7e24fb90eedb'
$lan=Get-Package 'iphone-mirror-1.8.3.zip' 'https://github.com/RayrenSX/iPhoneMirror/releases/download/v1.8.3/iPhoneMirror-v1.8.3-win-x64.zip' '97c5ded39a9437069cb24fd4ee59fe9775c1ebcf2700e3fd6305c9e424396bf0'
$report=[IO.Path]::GetTempFileName()
try {
    $run=Start-Process -FilePath $usb -ArgumentList ('--bundle-check "'+$report+'"') -PassThru -Wait -WindowStyle Hidden
    $result=Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
    if ($run.ExitCode -ne 0 -or !$result.passed) {throw 'USB engine validation failed'}
    foreach($name in 'iPhoneMirror.Core.dll','iPhoneMirror.UsbConfigurationSwitch.exe','libusb-1.0.dll','libusb0.dll','USBMirror.Driver.exe','LICENSE','SOURCE.md','runtime-provenance.json'){
        Copy-Item -LiteralPath (Join-Path $result.cacheDirectory $name) -Destination $Output -Force
    }
} finally {Remove-Item -LiteralPath $report}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z=[IO.Compression.ZipFile]::OpenRead($lan)
try {
    $prefix='iPhoneMirror-v1.8.3-win-x64/Wireless/UxPlay/'
    $target=[IO.Path]::GetFullPath((Join-Path $Output 'AirPlay'))+'\'
    foreach($entry in $z.Entries){
        if(!$entry.FullName.StartsWith($prefix) -or !$entry.Name){continue}
        $path=[IO.Path]::GetFullPath((Join-Path $target $entry.FullName.Substring($prefix.Length)))
        if(!$path.StartsWith($target,[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid archive path'}
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path,$true)
    }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($z.GetEntry('iPhoneMirror-v1.8.3-win-x64/THIRD_PARTY_NOTICES.md'),(Join-Path $Output 'THIRD_PARTY_NOTICES.md'),$true)
} finally {$z.Dispose()}
$plugins=Get-Package 'uxplay-windows-2.0.0.1736.zip' 'https://github.com/leapbtw/uxplay-windows/releases/download/2.0.0.1736/uxplay-windows.zip' '9d3a51c15fc9db857351195e7eb7bbb21700d9ae25d936a54bcf8536b62cca18'
$z=[IO.Compression.ZipFile]::OpenRead($plugins)
try {
    foreach($name in 'playback','autodetect','volume','level'){
        $rel="lib/gstreamer-1.0/libgst$name.dll"
        [IO.Compression.ZipFileExtensions]::ExtractToFile($z.GetEntry($rel),(Join-Path "$Output\AirPlay" $rel),$true)
    }
} finally {$z.Dispose()}
$hostFile="$Output\AirPlay\iPhoneMirror.UxPlayHost.exe"
$gstBase='https://repo.msys2.org/mingw/ucrt64'
$gstPlugin='mingw-w64-ucrt-x86_64-gst-plugins-bad-1.28.3-1-any.pkg.tar.zst'
$gstLibs='mingw-w64-ucrt-x86_64-gst-plugins-bad-libs-1.28.3-1-any.pkg.tar.zst'
$archive=Get-Package $gstPlugin "$gstBase/$gstPlugin" '9523E9AD4A48A9A494552817BAE82B5BA0E6309CE31211C37FEBC5B9627633EC'
& tar.exe -xf $archive -C "$Output\AirPlay" --strip-components 1 'ucrt64/lib/gstreamer-1.0/libgstd3d11.dll'
if($LASTEXITCODE){throw 'Could not extract the AirPlay Direct3D plugin.'}
$archive=Get-Package $gstLibs "$gstBase/$gstLibs" 'FC5E30399874633CD235DC9198883EE92F25738D38EA5931740AFD2BE3306271'
& tar.exe -xf $archive -C "$Output\AirPlay" --strip-components 1 'ucrt64/bin/libgstd3d11-1.0-0.dll' 'ucrt64/bin/libgstd3dshader-1.0-0.dll' 'ucrt64/bin/libgstdxva-1.0-0.dll' 'ucrt64/bin/libgstcodecs-1.0-0.dll'
if($LASTEXITCODE){throw 'Could not extract the AirPlay Direct3D dependencies.'}
if(Test-Path -LiteralPath $AirPlayHost){
    if((Get-FileHash -LiteralPath $AirPlayHost).Hash -ne (Get-Content "$PSScriptRoot\Host.sha256").Trim()){throw 'Unexpected AirPlay host digest'}
    Copy-Item -LiteralPath $AirPlayHost -Destination $hostFile -Force
}else{& "$PSScriptRoot\Build-Host.ps1" -Destination $hostFile}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if($UseReleaseBinaries){
    $manifest=Get-Content -LiteralPath "$PSScriptRoot\WiredCast.sha256" -Raw | ConvertFrom-Json
    foreach($file in 'WiredCast.exe','WiredCast.UsbMode.exe','WiredCast.UsbDhcp.exe'){
        if((Get-FileHash -LiteralPath "$PSScriptRoot\$file").Hash -ne $manifest.$file){throw "Unexpected release digest for $file"}
        Copy-Item -LiteralPath "$PSScriptRoot\$file" -Destination $Output -Force
    }
}else{
& $compiler /nologo /codepage:65001 /reference:System.Management.dll /reference:System.Web.Extensions.dll /target:winexe /platform:x64 /optimize+ "/out:$Output\WiredCast.exe" "$PSScriptRoot\WiredCast.cs" "$PSScriptRoot\Capture.cs" "$PSScriptRoot\NetworkStatus.cs" "$PSScriptRoot\Settings.cs" "$PSScriptRoot\Recovery.cs" "$PSScriptRoot\Bonjour.cs"
if($LASTEXITCODE){throw 'Compilation failed'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ "/out:$Output\WiredCast.UsbMode.exe" "$PSScriptRoot\ModeTool.cs" "$PSScriptRoot\UsbPort.cs"
if($LASTEXITCODE){throw 'USB mode tool compilation failed'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ "/out:$Output\WiredCast.UsbDhcp.exe" "$PSScriptRoot\UsbDhcp.cs"
if($LASTEXITCODE){throw 'USB DHCP helper compilation failed'}
}
Copy-Item -LiteralPath "$PSScriptRoot\InternetMode.ps1","$PSScriptRoot\Share-Internet.ps1","$PSScriptRoot\UsbState.ps1","$PSScriptRoot\WinNat.ps1","$PSScriptRoot\README.md","$PSScriptRoot\Architecture.md","$PSScriptRoot\Troubleshooting.md","$PSScriptRoot\Test-results.md","$PSScriptRoot\Uninstall.ps1" -Destination $Output -Force
Write-Host "Built $Output\WiredCast.exe"
