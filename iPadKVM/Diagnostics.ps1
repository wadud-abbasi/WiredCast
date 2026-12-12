param([switch]$Lan)
$ErrorActionPreference='Stop'
$cli=Join-Path $PSScriptRoot 'ipadbridge.exe'
if(!(Test-Path $cli)){$cli=Join-Path $PSScriptRoot 'bin\ipadbridge.exe'}
if(!(Test-Path $cli)){throw 'Build iPadKVM first.'}
$flags=@()
if($Lan){$flags+='--lan'}
& $cli self-test
if($LASTEXITCODE){throw 'Self-test failed'}
& $cli preview
& $cli list-devices @flags
& $cli probe @flags
if($LASTEXITCODE){throw 'Probe failed. Check the iPad, trust status and selected input link.'}
