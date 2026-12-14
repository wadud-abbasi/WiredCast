param([string]$Output = $PSScriptRoot, [switch]$Test)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $Output 'WiredCast.Probe.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:exe "/out:$exe" "$PSScriptRoot\..\src\Version.cs" `
    /reference:System.Management.dll /reference:System.Web.Extensions.dll `
    "/resource:$PSScriptRoot\display_probe.py,display_probe.py" "$PSScriptRoot\Probe.cs" `
    "$PSScriptRoot\..\src\NetworkStatus.cs" "$PSScriptRoot\..\src\Bonjour.cs"
if ($LASTEXITCODE) { throw 'Display probe compilation failed' }
if ($Test) {
    & $exe --help
    if ($LASTEXITCODE) { throw 'Display probe launch failed' }
    $python = Join-Path $env:LOCALAPPDATA 'WiredCast\kvm\runtime\Scripts\python.exe'
    if (Test-Path $python) { & $python -B "$PSScriptRoot\test_probe.py" }
    else { & py -3.12 -B "$PSScriptRoot\test_probe.py" }
    if ($LASTEXITCODE) { throw 'Display probe tests failed' }
}
