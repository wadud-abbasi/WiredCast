# Run from the Documents checkout in an elevated PowerShell window.
$ErrorActionPreference = 'Stop'
$target = Join-Path ${env:ProgramFiles(x86)} 'uxplay-windows\WiredCast'
$source = $PSScriptRoot
if ([IO.Path]::GetFullPath($source) -eq [IO.Path]::GetFullPath($target)) { throw 'Run this from the Documents checkout.' }
if (!(Test-Path (Join-Path (Split-Path $target) 'uxplay-windows.exe'))) { throw 'Install uxplay-windows first.' }
$sourceFiles = @('WiredCast.cs','WiredCast.exe','USBMirror-0.4.1-win-x64.exe','Build.ps1','README.md','Test-Receivers.py','Install-ProjectCopy.ps1')
foreach ($name in $sourceFiles) {if (!(Test-Path -LiteralPath (Join-Path $source $name))) {throw "Missing $name"}}
if (!(Test-Path "$source\upstream\USBMirror\src\main.cpp")) {throw 'Initialize the USBMirror submodule first.'}
New-Item -ItemType Directory -Force $target | Out-Null
foreach ($name in $sourceFiles) {
    $existing = Join-Path $target $name
    $file = Join-Path $source $name
    if ((Test-Path -LiteralPath $existing) -and (Get-FileHash $existing).Hash -eq (Get-FileHash $file).Hash) {continue}
    Copy-Item -LiteralPath $file -Destination $target -Force
}
# Export the upstream source tree without copying its Git worktree pointer.
& robocopy "$source\upstream\USBMirror" "$target\upstream\USBMirror" /E /XD .git /XF .git /R:1 /W:1 /NFL /NDL /NJH /NJS
if ($LASTEXITCODE -ge 8) {throw "Source copy failed ($LASTEXITCODE)"}
exit 0
