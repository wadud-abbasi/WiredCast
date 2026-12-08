param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference='Stop'
$dir=Join-Path $env:LOCALAPPDATA 'WiredCast\Packages\host-source'
New-Item -ItemType Directory -Force $dir | Out-Null
$url='https://raw.githubusercontent.com/elghifari/USBMirror/dccb2bcd29f672d0c7b6af9997bde7b60c9ab025/third_party/capture-engine/src'
foreach($inputFile in @(@('UxPlayHost/UxPlayHost.cpp','7d210613f229de2e6318f7ef0d9c470c4b3c439c01c6c80564410c9b5f9d9891'),@('WirelessHost/IpcProtocol.h','62b4f1adab9b424c2c22ef9722e0844463e2fe3f21a5c34f241ff9cf65347363'))){
    $path=Join-Path $dir (Split-Path $inputFile[0] -Leaf)
    if(!(Test-Path $path) -or (Get-FileHash $path).Hash -ne $inputFile[1]){& curl.exe -fsSL "$url/$($inputFile[0])" -o $path}
    if((Get-FileHash $path).Hash -ne $inputFile[1]){throw 'Unexpected upstream source digest'}
}
$src=[IO.File]::ReadAllText("$dir\UxPlayHost.cpp")
$old='const auto resolution = std::format(L"{}x{}@{}", width, height, fps);'
$new=@"
auto option = [](const wchar_t *key, std::wstring fallback) {
        wchar_t buf[512]{};
        auto n=GetEnvironmentVariableW(key,buf,512);
        return n && n<512 ? std::wstring(buf,n) : fallback;
    };
    const auto rate = option(L"WIREDCAST_FPS", std::to_wstring(fps));
    const auto resolution = option(L"WIREDCAST_AIRPLAY_SIZE", std::format(L"{}x{}", width, height)) + L"@" + rate;
"@
$src=$src.Replace($old,$new).Replace('L" -fps " + std::to_wstring(fps)','L" -fps " + rate').Replace('L" -vsync no -nofreeze -nohold";','L" -vsync " + option(L"WIREDCAST_VSYNC",L"no") + L" -nofreeze -nohold " + option(L"WIREDCAST_EXTRA",L"");')
$src=[regex]::Replace($src,'const auto name = configured_name \+ L"-UxPlay-" \+\s*std::to_wstring\(GetCurrentProcessId\(\)\);','const auto name = configured_name;')
$src=$src.Replace('quote_argument(decoder)', 'quote_argument(option(L"WIREDCAST_AIRPLAY_DECODER",decoder))')
$src=$src.Replace('L" -m " + device_id','L" -m " + option(L"WIREDCAST_DEVICE_ID",device_id)')
$src=$src.Replace('SetEnvironmentVariableW(L"GST_REGISTRY", (root / L"gst-registry.bin").c_str());','// WiredCast sets a per-user GStreamer cache before starting the receiver.')
[IO.File]::WriteAllText("$dir\WiredCastHost.cpp",$src)
$vs=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$vs){throw 'Building the AirPlay host from source requires Visual C++ Build Tools. The release ZIP includes the compiled host.'}
$batch="@echo off\r\ncall ""$vs\Common7\Tools\VsDevCmd.bat"" -arch=x64 -no_logo\r\nif errorlevel 1 exit /b 1\r\ncl /nologo /std:c++20 /O2 /EHsc /utf-8 /MT /DUNICODE /D_UNICODE /DNOMINMAX /DWIN32_LEAN_AND_MEAN WiredCastHost.cpp /Fe:WiredCastHost.exe /link /Brepro advapi32.lib user32.lib\r\n".Replace('\r\n',[Environment]::NewLine)
[IO.File]::WriteAllText("$dir\compile.cmd",$batch)
Push-Location $dir
try { & .\compile.cmd; if($LASTEXITCODE){throw 'AirPlay host compilation failed'}; Copy-Item 'WiredCastHost.exe' $Destination -Force } finally {Pop-Location}
