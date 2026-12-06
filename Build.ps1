$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$PSScriptRoot\WiredCast.exe" "$PSScriptRoot\WiredCast.cs"
if ($LASTEXITCODE) { throw 'WiredCast compilation failed' }
$file = Join-Path $PSScriptRoot 'USBMirror-0.4.1-win-x64.exe'
$hash = '82DBDBF17FB0BBBCFEC1598E19B1DD758D7475596E3385E7D44B7E24FB90EEDB'
if (!(Test-Path -LiteralPath $file)) {
    $cached = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'Downloads\USBMirror-0.4.1-win-x64.exe'
    if ((Test-Path $cached) -and (Get-FileHash $cached).Hash -eq $hash) { Copy-Item -LiteralPath $cached -Destination $file }
    else {
        $tmp = [IO.Path]::GetTempFileName()
        try {
            Invoke-WebRequest -UseBasicParsing 'https://github.com/elghifari/USBMirror/releases/download/v0.4.1/USBMirror-0.4.1-win-x64.exe' -OutFile $tmp
            if ((Get-FileHash $tmp).Hash -ne $hash) { throw 'USB Mirror download hash mismatch' }
            Copy-Item -LiteralPath $tmp -Destination $file
        } finally { Remove-Item -LiteralPath $tmp }
    }
}
if ((Get-FileHash $file).Hash -ne $hash) { throw 'Unexpected USB Mirror executable hash' }
