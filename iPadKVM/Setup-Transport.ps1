param(
    [string]$Python='3.12',
    [string]$DataRoot=(Join-Path $env:LOCALAPPDATA 'WiredCast\iPadKVM')
)
$ErrorActionPreference='Stop'
$runtime=Join-Path $DataRoot 'runtime'
$tools=Join-Path $DataRoot 'tools'
$archive=Join-Path $tools 'uv-0.13.6.zip'
$uv=Join-Path $tools 'uv.exe'
$sha='A2A8820D5EEA32F08EF467EF3B7F66883A9B076D5737A2FC2FBB5F458D1BB50F'
New-Item -ItemType Directory -Force $tools | Out-Null
if(!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $sha){
    & curl.exe --fail --silent --show-error --location 'https://github.com/astral-sh/uv/releases/download/0.13.6/uv-x86_64-pc-windows-msvc.zip' --output $archive
    if($LASTEXITCODE -or (Get-FileHash -LiteralPath $archive).Hash -ne $sha){throw 'The input setup download failed verification. Check internet access and retry.'}
}
Expand-Archive -LiteralPath $archive -DestinationPath $tools -Force
& $uv venv --allow-existing --python $Python $runtime
if($LASTEXITCODE){throw 'Could not prepare the per-user Python environment. Close other iPadKVM sessions and retry.'}
# The pinned archive omits Git metadata. Supply the version from the same commit.
$previous=$env:SETUPTOOLS_SCM_PRETEND_VERSION_FOR_PYMOBILEDEVICE3
try {
    $env:SETUPTOOLS_SCM_PRETEND_VERSION_FOR_PYMOBILEDEVICE3='11.75.1.dev4+g0998aed47'
    & $uv pip install --python "$runtime\Scripts\python.exe" -r "$PSScriptRoot\requirements.txt"
    if($LASTEXITCODE){throw 'Could not install the Apple input dependencies. Check internet access and retry.'}
    & "$runtime\Scripts\python.exe" -I -B -c "import win32clipboard, PIL, pymobiledevice3.remote.core_device.pasteboard_service"
    if($LASTEXITCODE){throw 'The input runtime did not pass its import check.'}
} finally {
    $env:SETUPTOOLS_SCM_PRETEND_VERSION_FOR_PYMOBILEDEVICE3=$previous
}
