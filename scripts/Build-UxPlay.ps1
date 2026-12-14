param([Parameter(Mandatory=$true)][string]$Destination,
      [string]$Toolchain="$env:LOCALAPPDATA\WiredCast\Packages\toolchain\msys64\ucrt64",
      [string]$OpenSsl="$env:LOCALAPPDATA\WiredCast\Packages\toolchain\openssl3\ucrt64")
$ErrorActionPreference='Stop'
$commit='aec205d49302df8d4eb291b9e927ed428b2d0166'
$source=Join-Path $env:LOCALAPPDATA ('WiredCast\Packages\UxPlay-'+$commit+'-'+[Guid]::NewGuid().ToString('N'))
$compiler=Join-Path $Toolchain 'bin\cmake.exe'
if(!(Test-Path $compiler)){throw 'Set -Toolchain to an MSYS2 UCRT64 prefix with GCC, Ninja, CMake, pkgconf, libplist and gst-plugins-base installed.'}
if(!(Test-Path "$OpenSsl\lib\libcrypto.dll.a")){$OpenSsl=$Toolchain}
$previousPath=$env:Path
try {
    $env:Path="$Toolchain\bin;$env:Path"
    git init -q $source
    if($LASTEXITCODE){throw 'Could not create the UxPlay source checkout.'}
    git -C $source fetch -q --depth 1 https://github.com/FDH2/UxPlay.git $commit
    if($LASTEXITCODE){throw 'Could not fetch pinned UxPlay source.'}
    git -C $source checkout -q --detach FETCH_HEAD
    if((git -C $source rev-parse HEAD) -ne $commit){throw 'Unexpected UxPlay revision.'}
    git -C $source apply --index "$PSScriptRoot\UxPlay-usb.patch"
    if($LASTEXITCODE){throw 'Could not apply USB binding patch.'}
    Copy-Item -LiteralPath "$PSScriptRoot\WiredCastY4m.h" -Destination "$source\renderers\WiredCastY4m.h"
    git -C $source add -- renderers/WiredCastY4m.h
    if($LASTEXITCODE){throw 'Could not include rotation support in the UxPlay source archive.'}
    & $compiler -S $source -B "$source\build" -G Ninja -DNO_MARCH_NATIVE=ON -DCMAKE_BUILD_TYPE=Release "-DOPENSSL_INCLUDE_DIR=$OpenSsl/include" "-DLIB_EAY=$OpenSsl/lib/libcrypto.dll.a" '-DCMAKE_EXE_LINKER_FLAGS=-static-libgcc -static-libstdc++'
    if($LASTEXITCODE){throw 'UxPlay configuration failed.'}
    & $compiler --build "$source\build" -j 8
    if($LASTEXITCODE){throw 'UxPlay compilation failed.'}
    $exe="$source\build\uxplay.exe"
    $imports=& "$Toolchain\bin\objdump.exe" -p $exe
    if(!($imports -match 'DLL Name: libcrypto-3-x64.dll')){throw 'The packaged GStreamer runtime requires an OpenSSL 3 UCRT64 development prefix.'}
    Copy-Item -LiteralPath $exe -Destination $Destination -Force
    $tree=git -C $source write-tree
    git -C $source archive --format=zip "--output=$(Join-Path (Split-Path $Destination) 'UxPlay-source.zip')" $tree
    if($LASTEXITCODE){throw 'Could not package the corresponding modified UxPlay source.'}
} finally {$env:Path=$previousPath}
